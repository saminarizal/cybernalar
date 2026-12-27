"""Menjalankan alat pemindai resmi pada target yang diotorisasi (ADR-0025).

Gerbang di sini adalah pemeriksaan kedua; .NET sudah memeriksa otorisasi dan cakupan. Engine
menolak target web yang host-nya tidak ada di `allowed_hosts`, menolak lalu lintas jaringan yang
belum disetujui, menjalankan proses tanpa shell dengan lingkungan yang dibersihkan, dan
menghentikan proses saat dibatalkan atau melewati batas waktu.
"""

from __future__ import annotations

import hashlib
import ipaddress
import json
import os
import re
import subprocess
import sys
import time
import urllib.parse
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.importers.base import ImportErrorCode
from app.jobs.store import JobContext
from app.tools.manager import ToolManager

CODE_TOOLS = ("opengrep", "gitleaks", "trivy", "osv-scanner")
WEB_TOOLS = ("zap", "nuclei")
TOOL_DEPENDENCIES = {
    "opengrep": ("opengrep", "opengrep-rules"),
    "gitleaks": ("gitleaks",),
    "trivy": ("trivy",),
    "osv-scanner": ("osv-scanner",),
    "zap": ("zap",),
    "nuclei": ("nuclei", "nuclei-templates"),
}
EXPECTED_FORMAT = {
    "opengrep": "semgrep-json",
    "gitleaks": "gitleaks-json",
    "trivy": "trivy-json",
    "osv-scanner": "osv-json",
    "zap": "zap-json",
    "nuclei": "nuclei-jsonl",
}
# Bahasa aturan Opengrep yang dipakai: memuat seluruh repositori juga membaca berkas non-aturan.
OPENGREP_RULE_DIRS = (
    "python",
    "javascript",
    "typescript",
    "java",
    "go",
    "php",
    "ruby",
    "csharp",
    "kotlin",
    "c",
    "scala",
    "rust",
    "swift",
    "terraform",
    "dockerfile",
    "yaml",
    "json",
    "html",
    "generic",
)
NUCLEI_EXCLUDED_TAGS = (
    "intrusive",
    "dos",
    "fuzz",
    "fuzzing",
    "bruteforce",
    "brute-force",
    "default-login",
    "sqli",
    "xss",
    "rce",
    "lfi",
    "rfi",
    "ssrf",
    "ssti",
    "xxe",
    "injection",
    "traversal",
    "file-upload",
    "oast",
    "oob",
    "auth-bypass",
    "takeover",
)
STDERR_TAIL = 4000
HOST_RE = re.compile(r"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)*$")


@dataclass(slots=True)
class ScanRequest:
    tool_id: str
    target_path: str | None
    target_url: str | None
    allowed_hosts: tuple[str, ...]
    allow_tool_data: bool
    allow_osv_api: bool
    allow_target_network: bool
    output_dir: str
    timeout_s: int
    max_duration_min: int
    rate_per_s: int
    extra: dict[str, Any] = field(default_factory=dict)


def parse_request(payload: dict[str, Any]) -> ScanRequest:
    target = payload["target"]
    network = payload.get("network", {})
    limits = payload.get("limits", {})
    return ScanRequest(
        tool_id=str(payload["tool_id"]),
        target_path=target.get("path"),
        target_url=target.get("url"),
        allowed_hosts=tuple(h.lower().rstrip(".") for h in payload.get("allowed_hosts", [])),
        allow_tool_data=bool(network.get("tool_data", False)),
        allow_osv_api=bool(network.get("osv_api", False)),
        allow_target_network=bool(network.get("target", False)),
        output_dir=str(payload["output_dir"]),
        timeout_s=int(limits.get("timeout_s", 1800)),
        max_duration_min=int(limits.get("max_duration_min", 10)),
        rate_per_s=int(limits.get("rate_per_s", 5)),
    )


def check_target(req: ScanRequest) -> None:
    if req.tool_id in CODE_TOOLS:
        if not req.target_path or req.target_url:
            raise ProblemError(
                ProblemCode.VALIDATION_FAILED, 400, "Code scans need a local folder as target."
            )
        path = Path(req.target_path)
        if not path.is_absolute() or not path.is_dir():
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Target folder not found.")
        if path.resolve() == Path(path.resolve().anchor):
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Scanning a whole drive is not allowed.")
        return
    if req.tool_id not in WEB_TOOLS:
        raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, f"Unknown scanner: {req.tool_id}.")
    if not req.target_url or req.target_path:
        raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Web scans need a URL as target.")
    parsed = urllib.parse.urlsplit(req.target_url)
    host = (parsed.hostname or "").lower().rstrip(".")
    if parsed.scheme not in ("http", "https") or not host or parsed.username or parsed.password:
        raise ProblemError(
            ProblemCode.VALIDATION_FAILED, 400, "Target URL must be http(s) without credentials."
        )
    if not req.allowed_hosts or host not in req.allowed_hosts:
        raise ProblemError(
            ProblemCode.VALIDATION_FAILED,
            403,
            f"Host {host} is not in this assessment's authorized scope.",
        )
    for allowed in req.allowed_hosts:
        if not _valid_host(allowed):
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, f"Invalid allowed host: {allowed}.")
    if not req.allow_target_network:
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED,
            403,
            "Network access for this project's authorized targets is turned off.",
        )


def _valid_host(host: str) -> bool:
    try:
        ipaddress.ip_address(host)
        return True
    except ValueError:
        return bool(HOST_RE.match(host)) and len(host) <= 253


def check_network(req: ScanRequest, tools: ToolManager) -> None:
    if req.tool_id == "osv-scanner" and not req.allow_osv_api:
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED,
            403,
            "OSV-Scanner sends package names and versions to api.osv.dev; allow it first.",
        )
    if req.tool_id == "trivy" and not req.allow_tool_data and not _trivy_db_cached(tools):
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED,
            403,
            "Trivy needs to download its vulnerability database once; allow tool data downloads first.",
        )


def _trivy_db_cached(tools: ToolManager) -> bool:
    return (tools.root / "trivy-cache" / "db" / "trivy.db").is_file()


# ---------------------------------------------------------------------- commands


def _zap_plan(req: ScanRequest, out_dir: Path) -> dict[str, Any]:
    include = [rf"^https?://{re.escape(h)}(:\d+)?(/.*)?$" for h in req.allowed_hosts]
    return {
        "env": {
            "contexts": [{"name": "cybernalar", "urls": [req.target_url], "includePaths": include}],
            "parameters": {"failOnError": True, "failOnWarning": False, "progressToStdout": True},
        },
        "jobs": [
            {
                "type": "passiveScan-config",
                "parameters": {"maxAlertsPerRule": 10, "scanOnlyInScope": True, "enableTags": False},
            },
            {
                "type": "spider",
                "parameters": {
                    "context": "cybernalar",
                    "url": req.target_url,
                    "maxDuration": req.max_duration_min,
                    "maxDepth": 5,
                    "maxChildren": 50,
                    "acceptCookies": True,
                },
            },
            {"type": "passiveScan-wait", "parameters": {"maxDuration": 10}},
            {
                "type": "report",
                "parameters": {
                    "template": "traditional-json",
                    "reportDir": str(out_dir),
                    "reportFile": "zap-report.json",
                },
            },
        ],
    }


def build_command(req: ScanRequest, tools: ToolManager, out_dir: Path, home: Path) -> tuple[list[str], Path]:
    """Mengembalikan (argv, berkas_keluaran). Tidak ada shell; semua argumen berupa daftar."""
    tid = req.tool_id
    if tid == "gitleaks":
        out = out_dir / "gitleaks.json"
        return [
            str(tools.resolve("gitleaks")),
            "dir",
            str(req.target_path),
            "--report-format",
            "json",
            "--report-path",
            str(out),
            "--redact",
            "--no-banner",
            "--exit-code",
            "0",
        ], out
    if tid == "opengrep":
        out = out_dir / "opengrep.json"
        rules = tools.resolve("opengrep-rules")
        argv = [
            str(tools.resolve("opengrep")),
            "scan",
            "--json-output",
            str(out),
            "--disable-version-check",
            "--timeout",
            "30",
            "--max-target-bytes",
            "2000000",
        ]
        for sub in OPENGREP_RULE_DIRS:
            if (rules / sub).is_dir():
                argv += ["--config", str(rules / sub)]
        argv.append(str(req.target_path))
        return argv, out
    if tid == "trivy":
        out = out_dir / "trivy.json"
        argv = [
            str(tools.resolve("trivy")),
            "fs",
            "--scanners",
            "vuln,misconfig",
            "--format",
            "json",
            "--output",
            str(out),
            "--cache-dir",
            str(tools.root / "trivy-cache"),
            "--quiet",
            "--no-progress",
            "--disable-telemetry",
        ]
        if not req.allow_tool_data:
            argv += ["--skip-db-update", "--skip-java-db-update", "--skip-check-update", "--offline-scan"]
        argv.append(str(req.target_path))
        return argv, out
    if tid == "osv-scanner":
        out = out_dir / "osv-scanner.json"
        return [
            str(tools.resolve("osv-scanner")),
            "scan",
            "source",
            "--recursive",
            "--format",
            "json",
            "--output-file",
            str(out),
            str(req.target_path),
        ], out
    if tid == "nuclei":
        out = out_dir / "nuclei.jsonl"
        return [
            str(tools.resolve("nuclei")),
            "-u",
            str(req.target_url),
            "-t",
            str(tools.resolve("nuclei-templates")),
            "-type",
            "http",
            "-etags",
            ",".join(NUCLEI_EXCLUDED_TAGS),
            "-severity",
            "low,medium,high,critical",
            "-ni",
            "-duc",
            "-nc",
            "-rl",
            str(max(1, min(req.rate_per_s, 20))),
            "-c",
            "2",
            "-timeout",
            "10",
            "-retries",
            "0",
            "-jsonl",
            "-o",
            str(out),
            "-silent",
        ], out
    if tid == "zap":
        out = out_dir / "zap-report.json"
        plan = out_dir / "zap-plan.yaml"
        plan.write_text(json.dumps(_zap_plan(req, out_dir), indent=2), encoding="utf-8")
        java = tools.resolve("temurin-jre")
        jar = tools.resolve("zap")
        return [
            str(java),
            "-Xmx1024m",
            "-jar",
            str(jar),
            "-cmd",
            "-silent",
            "-dir",
            str(home / "zap-home"),
            "-autorun",
            str(plan),
        ], out
    raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, f"Unknown scanner: {tid}.")


def _clean_env(home: Path) -> dict[str, str]:
    keep = (
        "PATH",
        "SystemRoot",
        "SYSTEMROOT",
        "WINDIR",
        "ComSpec",
        "PATHEXT",
        "LANG",
        "LC_ALL",
        "HTTPS_PROXY",
        "HTTP_PROXY",
        "NO_PROXY",
        "https_proxy",
        "http_proxy",
        "no_proxy",
        "SSL_CERT_FILE",
        "TMPDIR",
        "TEMP",
        "TMP",
        "NUMBER_OF_PROCESSORS",
        "PROCESSOR_ARCHITECTURE",
    )
    env = {k: v for k, v in os.environ.items() if k in keep}
    env["HOME"] = str(home)
    env["USERPROFILE"] = str(home)
    env["XDG_CONFIG_HOME"] = str(home / ".config")
    env["XDG_CACHE_HOME"] = str(home / ".cache")
    env["DO_NOT_TRACK"] = "1"
    env["TRIVY_DISABLE_TELEMETRY"] = "true"
    env["SEMGREP_SEND_METRICS"] = "off"
    return env


def _redact_argv(argv: list[str]) -> list[str]:
    return [Path(a).name if os.path.isabs(a) and i == 0 else a for i, a in enumerate(argv)]


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def run_scan(
    ctx: JobContext, workspace: Workspace, tools: ToolManager, payload: dict[str, Any]
) -> tuple[dict[str, Any], None]:
    req = parse_request(payload)
    check_target(req)
    for dep in TOOL_DEPENDENCIES[req.tool_id] + (("temurin-jre",) if req.tool_id == "zap" else ()):
        if not tools.is_installed(dep):
            raise ProblemError(
                ProblemCode.VALIDATION_FAILED, 409, f"{tools.entry(dep).name} is not installed yet."
            )
    check_network(req, tools)

    out_dir = workspace.resolve(req.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    home = tools.root / "home" / req.tool_id
    for sub in ("", ".config", ".cache"):
        (home / sub).mkdir(parents=True, exist_ok=True)
    argv, out_file = build_command(req, tools, out_dir, home)
    stderr_path = out_dir / f"{req.tool_id}.stderr.log"
    stdout_path = out_dir / f"{req.tool_id}.stdout.log"

    ctx.stage("scanning")
    started = time.monotonic()
    flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) if os.name == "nt" else 0
    with stdout_path.open("wb") as so, stderr_path.open("wb") as se:
        proc = subprocess.Popen(  # noqa: S603 - argv daftar tetap, tanpa shell
            argv,
            cwd=out_dir,
            stdout=so,
            stderr=se,
            stdin=subprocess.DEVNULL,
            env=_clean_env(home),
            creationflags=flags,
            start_new_session=os.name != "nt",
        )
        reason: ImportErrorCode | None = None
        while proc.poll() is None:
            if ctx.cancel.cancelled:
                reason = ImportErrorCode.CANCELLED
            elif time.monotonic() - started > req.timeout_s:
                reason = ImportErrorCode.TIMEOUT
            if reason is not None:
                _stop(proc)
                break
            ctx.progress(int(time.monotonic() - started), req.timeout_s)
            time.sleep(0.5)
        exit_code = proc.wait()
    duration = round(time.monotonic() - started, 1)
    if reason is ImportErrorCode.CANCELLED or ctx.cancel.cancelled:
        raise ProblemError(ProblemCode.CANCELLED, 499, "Scan stopped by the user.")
    if reason is ImportErrorCode.TIMEOUT:
        raise ProblemError(
            ProblemCode.TIMEOUT, 504, f"Scan exceeded the {req.timeout_s}-second limit and was stopped."
        )

    ctx.stage("collecting")
    stderr_tail = stderr_path.read_bytes()[-STDERR_TAIL:].decode("utf-8", "replace")
    outputs = []
    warnings: list[str] = []
    if out_file.is_file() and out_file.stat().st_size > 0:
        outputs.append(
            {
                "path": workspace.relative(out_file),
                "sha256": _sha256(out_file),
                "size": out_file.stat().st_size,
                "expected_format": EXPECTED_FORMAT[req.tool_id],
            }
        )
    elif req.tool_id == "nuclei" and exit_code == 0:
        warnings.append("Nuclei found nothing to report.")
    elif req.tool_id == "osv-scanner" and exit_code in (0, 128):
        warnings.append("OSV-Scanner found no supported package manifests or lockfiles.")
    else:
        raise ProblemError(
            ProblemCode.INTERNAL,
            502,
            f"{tools.entry(req.tool_id).name} ended with exit code {exit_code} and wrote no report.",
        )
    entry = tools.entry(req.tool_id)
    return {
        "tool": {
            "id": entry.tool_id,
            "name": entry.name,
            "version": entry.version,
            "sha256": tools.artifact(req.tool_id).sha256,
        },
        "argv": _redact_argv(argv),
        "exit_code": exit_code,
        "duration_s": duration,
        "outputs": outputs,
        "warnings": warnings,
        "stderr_tail": stderr_tail,
        "network": {
            "target_hosts": list(req.allowed_hosts) if req.tool_id in WEB_TOOLS else [],
            "data_hosts": list(entry.data_hosts)
            if (req.allow_tool_data or req.tool_id == "osv-scanner")
            else [],
        },
    }, None


def _stop(proc: subprocess.Popen[bytes]) -> None:
    try:
        if sys.platform == "win32":
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(proc.pid)], capture_output=True, check=False)  # noqa: S603,S607
        else:
            os.killpg(proc.pid, 15)
        proc.wait(timeout=10)
    except (OSError, subprocess.TimeoutExpired):
        proc.kill()
