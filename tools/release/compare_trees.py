"""Bandingkan dua folder hasil build berkas demi berkas (SHA-256). Keluar 0 bila identik.

Tidak gagal keras bila berbeda: daftar berkas yang berbeda dicetak sebagai bukti reprodusibilitas
(atau ketidakreprodusibilan) dan dilaporkan apa adanya di docs/release/reproducibility.md.
"""

from __future__ import annotations

import argparse
import hashlib
import sys
from pathlib import Path


def tree(root: Path) -> dict[str, str]:
    return {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(root.rglob("*")) if p.is_file() and not p.is_symlink()}


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("a", type=Path)
    ap.add_argument("b", type=Path)
    ap.add_argument("--label", default="")
    args = ap.parse_args(argv)
    a, b = tree(args.a), tree(args.b)
    only = sorted(set(a) ^ set(b))
    diff = sorted(k for k in set(a) & set(b) if a[k] != b[k])
    print(f"=====REPRO {args.label}: {len(a)} berkas, berbeda {len(diff)}, hanya di satu sisi {len(only)}")
    for k in diff[:50]:
        print(f"  berbeda: {k}")
    for k in only[:50]:
        print(f"  hanya satu sisi: {k}")
    return 0 if not diff and not only else 1


if __name__ == "__main__":
    sys.exit(main())
