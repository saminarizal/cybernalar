"""Menyusun docs/release/package-verification.md dari log job workflow `release`.

Setiap baris tabel berasal dari baris `=====INSTALL-TEST <HASIL> <langkah> <detail>` yang dicetak
installer/windows/test_installer.ps1 dan installer/macos/test_dmg.sh; tidak ada yang diisi manual.
Pemakaian:
  python3 tools/release/package_verification.py --manifest release-manifest.json --run <id> \
      --windows-log win.log --macos-log mac.log --release-log release.log --assets-matched 8 > docs/release/package-verification.md
"""

from __future__ import annotations

import argparse
import json
import re
from pathlib import Path

LINE = re.compile(r"=====INSTALL-TEST (?P<result>\S+) (?P<step>\S+) ?(?P<detail>.*)$")
IMAGE = re.compile(r"^\S+\s+Image: (?P<image>\S+)")
TOOL = re.compile(r"=====TOOL (?P<tool>.+)$")
SIGN = re.compile(r"tanda tangan: (?P<kept>\d+) dipertahankan, (?P<adhoc>\d+) ad-hoc baru, (?P<failed>\d+) gagal")
SIGSTORE = re.compile(r"search\.sigstore\.dev\?logIndex=(?P<index>\d+)")
SUBJECTS = re.compile(r"Attestation created for (?P<n>\d+) subjects?")
HASIL = {"LULUS": "LULUS", "INFO": "INFO", "GAGAL": "GAGAL"}


def rows(log: str) -> list[tuple[str, str, str]]:
    out = []
    for line in log.splitlines():
        if "[36;1m" in line:  # baris perintah yang digaungkan Actions, bukan keluaran skrip
            continue
        if m := LINE.search(line):
            out.append((m["result"], m["step"], m["detail"].strip().replace("|", "\\|")))
    return out


def first(pattern: re.Pattern[str], log: str, group: str) -> str | None:
    for line in log.splitlines():
        if "[36;1m" in line:
            continue
        if m := pattern.search(line):
            return m[group]
    return None


def table(items: list[tuple[str, str, str]]) -> str:
    lines = ["| Hasil | Langkah | Detail |", "|---|---|---|"]
    lines += [f"| {HASIL.get(r, r)} | `{s}` | {d} |" for r, s, d in items]
    return "\n".join(lines)


def summary(items: list[tuple[str, str, str]]) -> str:
    graded = [r for r, _, _ in items if r != "INFO"]
    passed = sum(1 for r in graded if r == "LULUS")
    return f"{passed} dari {len(graded)} langkah lulus."


def thousands(n: int) -> str:
    return f"{n:,}".replace(",", ".")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--manifest", type=Path, required=True)
    ap.add_argument("--run", required=True)
    ap.add_argument("--windows-log", type=Path, required=True)
    ap.add_argument("--macos-log", type=Path, required=True)
    ap.add_argument("--release-log", type=Path, required=True)
    ap.add_argument("--assets-matched", type=int, required=True)
    ap.add_argument("--date", required=True)
    a = ap.parse_args()
    manifest = json.loads(a.manifest.read_text())
    win, mac, rel = (p.read_text(encoding="utf-8", errors="replace") for p in (a.windows_log, a.macos_log, a.release_log))
    version, commit = manifest["version"], manifest["commit"]
    installers = [f for f in manifest["files"] if f.get("kind") == "installer"]
    win_rows, mac_rows = rows(win), rows(mac)
    inno = first(TOOL, win, "tool") or "Inno Setup (versi tidak tercatat)"
    if inno.endswith(" 0.0.0.0"):
        # FileVersion ISCC.exe terbaca 0.0.0.0: pembacaan versinya gagal, bukan versi Inno Setup sebenarnya.
        inno = "Inno Setup 6 (versi berkas ISCC.exe tidak terbaca di log)"
    sign = first(SIGN, mac, "kept"), first(SIGN, mac, "adhoc"), first(SIGN, mac, "failed")
    out = [
        f"# Hasil verifikasi paket {version}",
        "",
        f"> Dari workflow `release` run [{a.run}](https://github.com/saminarizal/cybernalar/actions/runs/{a.run}) "
        f"(dijalankan dengan `draft_release=true`, menghasilkan draft rilis v{version}), commit `{commit[:7]}`, {a.date}. "
        "Setiap baris berasal dari keluaran `=====INSTALL-TEST` skrip uji (`installer/windows/test_installer.ps1`, "
        "`installer/macos/test_dmg.sh`), disusun oleh `tools/release/package_verification.py`, tidak diisi manual.",
        "> Lingkungan: runner GitHub Actions yang baru dibuat untuk setiap job, berbasis image GitHub dengan perangkat "
        "pengembang terpasang. **Bukan** instalasi OS bersih dan **bukan** perangkat pengguna.",
        "",
        "## Berkas",
        "| Berkas | Ukuran (byte) | SHA-256 |",
        "|---|---|---|",
        *[f"| `{f['name']}` | {thousands(f['size'])} | `{f['sha256']}` |" for f in installers],
        "",
        f"Checksum di `release-manifest.json` dan `SHA256SUMS.txt` sama dengan digest SHA-256 yang dicatat GitHub untuk "
        f"setiap aset draft rilis ({a.assets_matched} berkas dicocokkan, {a.date}). Atestasi provenance: "
        f"{first(SUBJECTS, rel, 'n') or '?'} berkas, log transparansi Sigstore index {first(SIGSTORE, rel, 'index') or '?'}. "
        "Paket dari run lain memiliki checksum berbeda karena installer dan DMG belum reprodusibel byte demi byte; "
        "checksum yang berlaku adalah checksum dari run yang menghasilkan rilis.",
        "",
        f"## Windows (`{first(IMAGE, win, 'image') or '?'}`, x64, {inno})",
        summary(win_rows),
        "",
        table(win_rows),
        "",
        f"## macOS (`{first(IMAGE, mac, 'image') or '?'}`, Apple Silicon)",
        f"{summary(mac_rows)} Tanda tangan: {sign[0]} berkas sudah memiliki tanda tangan valid dan dipertahankan, "
        f"{sign[1]} berkas diberi tanda tangan ad-hoc baru, {sign[2]} gagal.",
        "",
        table(mac_rows),
        "",
        "`gatekeeper-menolak-sesuai-harapan`: berkas ditandai karantina seperti hasil unduhan, lalu dinilai `spctl`. "
        "Penolakan adalah hasil yang benar untuk paket tanpa Developer ID dan notarisasi, dan menjadi dasar langkah "
        '"Open Anyway" di panduan instalasi.',
        "",
        "## Belum diverifikasi",
        "- Pemasangan di Windows 10, Windows 11 dengan Smart App Control aktif, dan Windows on Arm.",
        "- Pemasangan lewat unduhan peramban sungguhan di macOS (alur Gatekeeper interaktif) dan di macOS 26.",
        "- Mac Intel: tidak ada paket (ADR-0008).",
        "- Pembaruan dari 0.1.0-rc.1 ke versi ini di atas data pengguna yang sudah ada.",
        "",
    ]
    print("\n".join(out))


if __name__ == "__main__":
    main()
