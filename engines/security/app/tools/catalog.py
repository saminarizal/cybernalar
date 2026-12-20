"""Katalog alat eksternal yang laporannya dapat diimpor.

Fakta lisensi, format, dan platform diverifikasi 2026-12-20 (docs/14). CyberNalar tidak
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

Category = Literal["sast", "dast", "sca", "configuration", "secrets"]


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
        license="LGPL-2.1 (engine); aturan registry Semgrep: Semgrep Rules License v1.0",
        import_formats=("semgrep-json", "sarif-2.1.0"),
        export_flags="semgrep scan --metrics=off --json-output=hasil.json --sarif-output=hasil.sarif",
        platforms="Linux, macOS, Windows (native sejak rilis musim gugur 2025)",
        executables=("semgrep", "opengrep"),
        probe_version=True,
        note='Sejak 1.100.0 beberapa field JSON/SARIF berisi "requires login" tanpa login.',
    ),
    ToolSpec(
        tool_id="bandit",
        name="Bandit",
        categories=("sast",),
        license="Apache-2.0",
        import_formats=("bandit-json", "sarif-2.1.0"),
        export_flags="bandit -r <dir> -f json -o hasil.json  (SARIF: pip install bandit[sarif]; -f sarif)",
        platforms="Semua platform dengan Python >= 3.10",
        executables=("bandit",),
        probe_version=True,
    ),
    ToolSpec(
        tool_id="zap",
        name="ZAP by Checkmarx",
        categories=("dast",),
        license="Apache-2.0",
        import_formats=("zap-json", "sarif-2.1.0"),
        export_flags="Report Generation: templat traditional-json atau sarif-json",
        platforms="Windows, Linux (Java 17+), macOS (JRE terbundel), Docker",
        executables=("zap.sh", "zap.bat", "zaproxy"),
        probe_version=False,
        extra_paths=(
            "/Applications/ZAP.app/Contents/Java/zap.sh",
            "/usr/share/zaproxy/zap.sh",
            "/opt/zaproxy/zap.sh",
            r"C:\Program Files\ZAP\Zed Attack Proxy\zap.bat",
        ),
        note="Tidak dijalankan untuk membaca versi (JVM dan pemeriksaan pembaruan); hanya keberadaan berkas.",
    ),
    ToolSpec(
        tool_id="trivy",
        name="Trivy",
        categories=("sca", "configuration", "secrets"),
        license="Apache-2.0",
        import_formats=("trivy-json", "sarif-2.1.0"),
        export_flags="trivy fs --scanners vuln,misconfig,secret --format json -o hasil.json <dir>",
        platforms="Linux, macOS, Windows",
        executables=("trivy",),
        probe_version=True,
        note="Hindari v0.69.4 dan image Docker Hub v0.69.5/v0.69.6 (GHSA-69fq-xp46-6x23); pin versi.",
    ),
    ToolSpec(
        tool_id="osv-scanner",
        name="OSV-Scanner v2",
        categories=("sca",),
        license="Apache-2.0",
        import_formats=("osv-json", "sarif-2.1.0"),
        export_flags="osv-scanner scan source -r <dir> --format json > hasil.json",
        platforms="Linux, macOS, Windows",
        executables=("osv-scanner",),
        probe_version=True,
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
