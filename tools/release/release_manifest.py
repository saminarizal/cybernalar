"""Manifest rilis (JSON) dari folder dist: nama, ukuran, SHA-256, jenis berkas, dan platform.

Dipakai website (website/build.py) agar halaman unduhan hanya menampilkan berkas yang benar-benar dibangun
dan diverifikasi CI. Tidak ada URL unduhan di sini; URL dibentuk website dari tag rilis setelah rilis terbit.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

KINDS = [
    (re.compile(r"-win-x64-setup\.exe$"), "installer", "Windows x64"),
    (re.compile(r"-macos-arm64\.dmg$"), "installer", "macOS Apple Silicon"),
    (re.compile(r"-macos-x64\.dmg$"), "installer", "macOS Intel"),
    (re.compile(r"\.cdx\.json$"), "sbom", None),
    (re.compile(r"-engine-manifest\.json$"), "engine-manifest", None),
    (re.compile(r"^SHA256SUMS\.txt$"), "checksums", None),
]

PLATFORMS = {"win-x64": "Windows x64", "osx-arm64": "macOS Apple Silicon", "osx-x64": "macOS Intel"}


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("dist", type=Path)
    p.add_argument("--version", required=True)
    p.add_argument("--commit", required=True)
    p.add_argument("--run", required=True)
    a = p.parse_args(argv)
    files = []
    for f in sorted(a.dist.iterdir()):
        if not f.is_file() or f.name == "release-manifest.json":
            continue
        kind, platform = next(((k, pl) for rx, k, pl in KINDS if rx.search(f.name)), ("other", None))
        platform = platform or next((pl for tag, pl in PLATFORMS.items() if f"-{tag}" in f.name), None)
        files.append({"name": f.name, "size": f.stat().st_size, "sha256": hashlib.sha256(f.read_bytes()).hexdigest(),
                      "kind": kind, "platform": platform})
    doc = {"product": "CyberNalar", "version": a.version, "prerelease": "-" in a.version, "commit": a.commit,
           "workflow_run": a.run, "signed": False, "notarized": False, "files": files}
    json.dump(doc, sys.stdout, indent=2)
    print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
