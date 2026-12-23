"""Versi produk dari Directory.Build.props (satu-satunya sumber) untuk CI rilis.

Mencetak/menulis:
    version  SemVer 2.0, mis. 0.1.0-rc.1
    numeric  versi 4 bagian untuk metadata Windows/macOS: a.b.c.N (rc.N -> N, rilis final -> 1000)
    epoch    SOURCE_DATE_EPOCH = waktu commit HEAD (build yang dapat direproduksi)
Bila dijalankan pada tag (GITHUB_REF=refs/tags/v*), tag harus sama dengan v<version>.
"""

from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SEMVER = re.compile(r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-rc\.([1-9]\d*))?$")


def read_version(props: Path = ROOT / "Directory.Build.props") -> tuple[str, str]:
    group = ET.parse(props).getroot().find("PropertyGroup")
    prefix = (group.findtext("VersionPrefix") or "").strip() if group is not None else ""
    suffix = (group.findtext("VersionSuffix") or "").strip() if group is not None else ""
    version = f"{prefix}-{suffix}" if suffix else prefix
    m = SEMVER.match(version)
    if not m:
        raise SystemExit(f"versi tidak valid atau pra-rilis selain rc.N: {version!r}")
    rc = m.group(4)
    numeric = f"{m.group(1)}.{m.group(2)}.{m.group(3)}.{rc if rc else 1000}"
    return version, numeric


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--github-output", type=Path)
    a = p.parse_args(argv)
    version, numeric = read_version()
    ref = os.environ.get("GITHUB_REF", "")
    if ref.startswith("refs/tags/") and ref != f"refs/tags/v{version}":
        raise SystemExit(f"tag {ref} tidak sama dengan versi v{version}")
    epoch = subprocess.run(["git", "log", "-1", "--format=%ct"], cwd=ROOT, check=True, capture_output=True, text=True).stdout.strip()
    lines = [f"version={version}", f"numeric={numeric}", f"epoch={epoch}"]
    print("\n".join(lines))
    if a.github_output:
        with a.github_output.open("a", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
