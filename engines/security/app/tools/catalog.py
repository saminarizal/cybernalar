"""Katalog alat eksternal yang laporannya dapat diimpor.

Fakta lisensi, format, dan platform diverifikasi 2026-12-20 (docs/14); alat 0.2.0 diverifikasi
2026-12-24 (docs/18; lisensi dari PyPI, registri npm, pkg.go.dev, dan Hackage). CyberNalar tidak
mendistribusikan dan tidak menjalankan pemindaian dengan alat-alat ini; ia membaca laporannya.
"""

from __future__ import annotations

import os
import platform
import re
import shutil
import subprocess
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Literal

Category = Literal["sast", "dast", "sca", "configuration", "secrets", "ai_ml"]


@dataclass(frozen=True, slots=True)
class ToolSpec:
    tool_id: str
    name: str
    categories: tuple[Category, ...]
    license: str
    import_formats: tuple[str, ...]
    export_flags: str
    platforms: str
    executables: tuple[str, ...]
    probe_version: bool
    extra_paths: tuple[str, ...] = ()
    note: str | None = None


TOOLS: tuple[ToolSpec, ...] = (
    ToolSpec(
        tool_id="semgrep",
        name="Semgrep CE / Opengrep",
        categories=("sast", "secrets"),
        license="LGPL-2.1 (engine); Semgrep registry rules: Semgrep Rules License v1.0",
        import_formats=("semgrep-json", "sarif-2.1.0"),
        export_flags="semgrep scan --metrics=off --json-output=results.json --sarif-output=results.sarif",
        platforms="Linux, macOS, Windows (native since the fall 2025 release)",
        executables=("semgrep", "opengrep"),
        probe_version=True,
        note='Since 1.100.0 some JSON/SARIF fields contain "requires login" when not logged in.',
    ),
    ToolSpec(
        tool_id="bandit",
        name="Bandit",
        categories=("sast",),
        license="Apache-2.0",
        import_formats=("bandit-json", "sarif-2.1.0"),
        export_flags="bandit -r <dir> -f json -o results.json  (SARIF: pip install bandit[sarif]; -f sarif)",
        platforms="All platforms with Python >= 3.10",
        executables=("bandit",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="zap",
        name="ZAP by Checkmarx",
        categories=("dast",),
        license="Apache-2.0",
        import_formats=("zap-json", "sarif-2.1.0"),
        export_flags="Report Generation: traditional-json or sarif-json template",
        platforms="Windows, Linux (Java 17+), macOS (JRE terbundel), Docker",
        executables=("zap.sh", "zap.bat", "zaproxy"),
        probe_version=False,
        extra_paths=(
            "/Applications/ZAP.app/Contents/Java/zap.sh",
            "/usr/share/zaproxy/zap.sh",
            "/opt/zaproxy/zap.sh",
            r"C:\Program Files\ZAP\Zed Attack Proxy\zap.bat",
        ),
        note="Not run to read the version (JVM and update checks); only file presence.",
    ),
    ToolSpec(
        tool_id="trivy",
        name="Trivy",
        categories=("sca", "configuration", "secrets"),
        license="Apache-2.0",
        import_formats=("trivy-json", "sarif-2.1.0"),
        export_flags="trivy fs --scanners vuln,misconfig,secret --format json -o results.json <dir>",
        platforms="Linux, macOS, Windows",
        executables=("trivy",),
        probe_version=True,
        note="Avoid v0.69.4 and Docker Hub images v0.69.5/v0.69.6 (GHSA-69fq-xp46-6x23); pin the version.",
    ),
    ToolSpec(
        tool_id="osv-scanner",
        name="OSV-Scanner v2",
        categories=("sca",),
        license="Apache-2.0",
        import_formats=("osv-json", "sarif-2.1.0"),
        export_flags="osv-scanner scan source -r <dir> --format json > results.json",
        platforms="Linux, macOS, Windows",
        executables=("osv-scanner",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="gitleaks",
        name="Gitleaks",
        categories=("secrets",),
        license="MIT",
        import_formats=("gitleaks-json", "sarif-2.1.0"),
        export_flags="gitleaks dir <dir> --redact --report-format json --report-path results.json",
        platforms="Linux, macOS, Windows",
        executables=("gitleaks",),
        probe_version=False,
        note="Use --redact; CyberNalar masks secrets on import either way.",
    ),
    ToolSpec(
        tool_id="grype",
        name="Grype",
        categories=("sca",),
        license="Apache-2.0",
        import_formats=("grype-json", "sarif-2.1.0"),
        export_flags="grype dir:<dir> -o json --file results.json",
        platforms="Linux, macOS, Windows",
        executables=("grype",),
        probe_version=False,
    ),
    ToolSpec(
        tool_id="pip-audit",
        name="pip-audit",
        categories=("sca",),
        license="Apache-2.0",
        import_formats=("pip-audit-json",),
        export_flags="pip-audit -r requirements.txt -f json -o results.json",
        platforms="All platforms with Python",
        executables=("pip-audit",),
        probe_version=True,
        note="pip-audit reports no severity; findings are imported as medium.",
    ),
    ToolSpec(
        tool_id="npm-audit",
        name="npm audit",
        categories=("sca",),
        license="Artistic-2.0 (npm CLI)",
        import_formats=("npm-audit-json",),
        export_flags="npm audit --json > results.json  (npm 7 or later)",
        platforms="Linux, macOS, Windows (Node.js)",
        executables=("npm",),
        probe_version=True,
        note="Only auditReportVersion 2 (npm 7+) is supported.",
    ),
    ToolSpec(
        tool_id="checkov",
        name="Checkov",
        categories=("configuration", "secrets"),
        license="Apache-2.0",
        import_formats=("sarif-2.1.0",),
        export_flags="checkov -d <dir> -o sarif --output-file-path <out-dir> --soft-fail",
        platforms="Linux, macOS, Windows (Python)",
        executables=("checkov",),
        probe_version=True,
        note="Import the SARIF report; the JSON report is not supported.",
    ),
    ToolSpec(
        tool_id="kics",
        name="KICS",
        categories=("configuration",),
        license="Apache-2.0",
        import_formats=("kics-json", "sarif-2.1.0"),
        export_flags="kics scan -p <dir> -o <out-dir> --report-formats json --output-name results",
        platforms="Linux, macOS, Windows, Docker",
        executables=("kics",),
        probe_version=False,
    ),
    ToolSpec(
        tool_id="hadolint",
        name="Hadolint",
        categories=("configuration",),
        license="GPL-3.0-only",
        import_formats=("hadolint-json", "sarif-2.1.0"),
        export_flags="hadolint --no-fail -f json Dockerfile > results.json",
        platforms="Linux, macOS, Windows, Docker",
        executables=("hadolint",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="modelscan",
        name="ModelScan",
        categories=("ai_ml",),
        license="Apache-2.0",
        import_formats=("modelscan-json",),
        export_flags="modelscan -p <model-dir> -r json -o results.json",
        platforms="All platforms with Python",
        executables=("modelscan",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="modelaudit",
        name="ModelAudit",
        categories=("ai_ml",),
        license="MIT",
        import_formats=("modelaudit-json", "sarif-2.1.0"),
        export_flags="modelaudit scan <model-dir> --format json --output results.json",
        platforms="All platforms with Python",
        executables=("modelaudit",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="nuclei",
        name="Nuclei",
        categories=("dast",),
        license="MIT",
        import_formats=("nuclei-jsonl",),
        export_flags=(
            "nuclei -u <authorized-url> -etags intrusive,dos,fuzz -omit-raw -jsonl-export results.jsonl"
        ),
        platforms="Linux, macOS, Windows",
        executables=("nuclei",),
        probe_version=False,
        note="Only scan targets you are authorized to test; -omit-raw keeps raw requests out of the report.",
    ),
    ToolSpec(
        tool_id="promptfoo",
        name="promptfoo",
        categories=("ai_ml", "dast"),
        license="MIT",
        import_formats=("promptfoo-json",),
        export_flags="promptfoo eval -c promptfooconfig.yaml --no-share -o results.json",
        platforms="Linux, macOS, Windows (Node.js)",
        executables=("promptfoo",),
        probe_version=False,
        note="Eval results only; red-team reports and shared evals are not imported.",
    ),
    ToolSpec(
        tool_id="codeql",
        name="CodeQL CLI",
        categories=("sast",),
        license="GitHub CodeQL Terms and Conditions (free for academic research and OSI-licensed code)",
        import_formats=("sarif-2.1.0",),
        export_flags="codeql database analyze <db> <suite> --format=sarif-latest --output=results.sarif",
        platforms="Linux, macOS, Windows",
        executables=("codeql",),
        probe_version=False,
        note="Private code requires a GitHub Code Security license.",
    ),
    ToolSpec(
        tool_id="garak",
        name="garak",
        categories=("ai_ml",),
        license="Apache-2.0",
        import_formats=("garak-hitlog",),
        export_flags=(
            "python -m garak --target_type <type> --target_name <model> --probes <probes> --report_prefix run"
        ),
        platforms="Linux, macOS, Windows (Python)",
        executables=("garak",),
        probe_version=False,
        note="Import <prefix>.hitlog.jsonl; pin the garak version (the report format can change).",
    ),
    ToolSpec(
        tool_id="burp",
        name="Burp Suite Professional",
        categories=("dast",),
        license="Commercial (PortSwigger); the scanner is in the Professional edition",
        import_formats=("burp-xml",),
        export_flags="Target > Issues > Report issues > XML (base64 requests/responses)",
        platforms="Windows, macOS, Linux",
        executables=(),
        probe_version=False,
        note="Tested with public sample exports (Burp 1.6 and 2020.12), not with a CyberNalar scan.",
    ),
    ToolSpec(
        tool_id="nessus",
        name="Nessus",
        categories=("dast", "configuration"),
        license="Commercial (Tenable); Nessus Essentials needs a registration code",
        import_formats=("nessus-xml",),
        export_flags="Scan > Export > Nessus (.nessus)",
        platforms="Windows, macOS, Linux",
        executables=(),
        probe_version=False,
        note="Tested with a public sample export, not with a CyberNalar scan.",
    ),
    ToolSpec(
        tool_id="openvas",
        name="OpenVAS / Greenbone Community Edition",
        categories=("dast", "configuration"),
        license="GPL-2.0-only (openvas-scanner)",
        import_formats=("openvas-xml",),
        export_flags="Scans > Reports > Download, format XML",
        platforms="Linux (Docker containers)",
        executables=(),
        probe_version=False,
    ),
    ToolSpec(
        tool_id="dependency-check",
        name="OWASP Dependency-Check",
        categories=("sca",),
        license="Apache-2.0",
        import_formats=("dependency-check-json", "sarif-2.1.0"),
        export_flags="dependency-check --scan <dir> --format JSON --nvdApiKey <key> --out <dir>",
        platforms="Linux, macOS, Windows (Java)",
        executables=("dependency-check.sh", "dependency-check.bat", "dependency-check"),
        probe_version=False,
        note="Needs a free NVD API key; without one the NVD API answers 429 and the data update fails.",
    ),
)

_VERSION = re.compile(r"(\d+\.\d+(?:\.\d+)?(?:[-+][0-9A-Za-z.]+)?)")


def _locate(spec: ToolSpec) -> Path | None:
    for exe in spec.executables:
        found = shutil.which(exe)
        if found:
            return Path(found)
    for extra in spec.extra_paths:
        candidate = Path(extra)
        if candidate.is_file():
            return candidate
    return None


def _probe(path: Path) -> str | None:
    env = {**os.environ, "SEMGREP_ENABLE_VERSION_CHECK": "0", "SEMGREP_SEND_METRICS": "off"}
    try:
        proc = subprocess.run(  # noqa: S603 - path dari PATH pengguna, argumen tetap, tanpa shell
            [str(path), "--version"],
            capture_output=True,
            text=True,
            timeout=15,
            stdin=subprocess.DEVNULL,
            env=env,
            check=False,
        )
    except (OSError, subprocess.TimeoutExpired):
        return None
    for line in (proc.stdout + "\n" + proc.stderr).splitlines():
        match = _VERSION.search(line)
        if match:
            return match.group(1)
    return None


def inventory(probe_versions: bool) -> list[dict[str, Any]]:
    """Ketersediaan alat di mesin ini. Versi hanya dibaca bila diminta (menjalankan `--version`)."""
    out: list[dict[str, Any]] = []
    for spec in TOOLS:
        path = _locate(spec)
        version = _probe(path) if path is not None and probe_versions and spec.probe_version else None
        out.append(
            {
                "id": spec.tool_id,
                "name": spec.name,
                "categories": list(spec.categories),
                "license": spec.license,
                "import_formats": list(spec.import_formats),
                "export_hint": spec.export_flags,
                "platforms": spec.platforms,
                "installed": path is not None,
                "executable": path.name if path is not None else None,
                "version": version,
                "version_probed": bool(path is not None and probe_versions and spec.probe_version),
                "note": spec.note,
            }
        )
    return out


def host_platform() -> str:
    return f"{platform.system()} {platform.machine()}"
