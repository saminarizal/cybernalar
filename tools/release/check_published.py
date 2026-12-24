"""Menandai website/data/release.json sebagai terbit hanya bila rilis GitHub untuk versinya sudah terbit
dan setiap berkas di manifest ada sebagai aset dengan digest SHA-256 yang sama. Dipakai deploy-website.

    gh api repos/<owner>/<repo>/releases/tags/v<versi> | python tools/release/check_published.py website/data/release.json
Masukan kosong (rilis belum terbit atau masih draft) = manifest tidak diubah, tautan unduhan tidak dibuat.
Untuk rilis yang terbit juga dicatat tanggal terbit dan `download_count` tiap aset dari API GitHub, beserta waktu
pembacaannya. Angka itu hitungan GitHub apa adanya (termasuk unduhan verifikasi rilis), bukan pelacakan pengunjung.
"""

from __future__ import annotations

import json
import sys
from datetime import UTC, datetime
from pathlib import Path


def main() -> int:
    path = Path(sys.argv[1])
    manifest = json.loads(path.read_text(encoding="utf-8"))
    raw = sys.stdin.read().strip()
    if not raw:
        print(f"rilis v{manifest['version']} belum terbit; halaman Unduhan tanpa tautan")
        return 0
    release = json.loads(raw)
    if release.get("draft") or release.get("tag_name") != f"v{manifest['version']}":
        print("rilis masih draft atau tag tidak cocok; halaman Unduhan tanpa tautan")
        return 0
    digests = {a["name"]: (a.get("digest") or "").removeprefix("sha256:") for a in release.get("assets", [])}
    bad = [f["name"] for f in manifest["files"] if digests.get(f["name"]) != f["sha256"]]
    if bad:
        print("aset rilis tidak cocok dengan manifest: " + ", ".join(bad), file=sys.stderr)
        return 1
    manifest["published"] = True
    manifest["published_at"] = release.get("published_at")
    counts = {a["name"]: a.get("download_count") for a in release.get("assets", [])}
    for f in manifest["files"]:
        f["downloads"] = counts.get(f["name"])
    manifest["downloads_checked_at"] = datetime.now(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
    path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"rilis v{manifest['version']} terbit; {len(manifest['files'])} berkas cocok dengan digest GitHub")
    return 0


if __name__ == "__main__":
    sys.exit(main())
