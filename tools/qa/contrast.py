"""Kontras warna WCAG 2.1 untuk token design system (kedua tema) dan warna kertas pratinjau laporan.

    python3 tools/qa/contrast.py [--json out.json]

Pasangan teks: ambang 4,5:1 (SC 1.4.3, teks normal). Pasangan non-teks (batas kontrol, fokus): 3:1 (SC 1.4.11).
Teks nonaktif dikecualikan oleh WCAG dan tidak dinilai. Keluar dengan kode 1 bila ada pasangan di bawah ambang.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

TEXT_PAIRS = [
    ("text/muted", "bg/raised"),
    ("text/muted", "bg/subtle"),
    ("text/secondary", "bg/subtle"),
    ("text/primary", "bg/hover"),
    ("accent/text", "bg/raised"),
    ("ai/text", "bg/raised"),
    ("status/success", "bg/surface"),
    ("status/warning", "bg/surface"),
    ("status/error", "bg/surface"),
    ("status/info", "bg/surface"),
    ("risk/critical", "bg/surface"),
    ("risk/high", "bg/surface"),
    ("risk/medium", "bg/surface"),
    ("risk/low", "bg/surface"),
]
NON_TEXT_PAIRS = [
    ("border/focus", "bg/canvas"),
    ("border/focus", "bg/surface"),
    ("border/strong", "bg/surface"),
    ("accent/default", "bg/surface"),
]
# Informasi saja: border/default dipakai untuk kartu, baris tabel, dan kontrol nonaktif (dekoratif/nonaktif,
# dikecualikan SC 1.4.11). Batas input memakai border/strong (Theming/FluentBridge.cs).
INFO_PAIRS = [("border/default", "bg/surface"), ("border/default", "bg/canvas")]
# Warna tetap kertas putih di pratinjau laporan (ReportPreviewView.axaml dan PaperColors di ReportViewModels.cs).
PAPER = [
    ("#111827", "#FFFFFF", "judul/isi"),
    ("#1F2937", "#FFFFFF", "paragraf"),
    ("#6B7280", "#FFFFFF", "label kunci"),
    ("#047857", "#FFFFFF", "judul bagian"),
    ("#6D28D9", "#F5F3FF", "label callout AI"),
    ("#B45309", "#FFFBEB", "label callout belum diverifikasi"),
    ("#1D4ED8", "#EFF6FF", "label callout info"),
    ("#1F2937", "#F5F3FF", "isi callout AI"),
    ("#1F2937", "#FFFBEB", "isi callout peringatan"),
    ("#111827", "#F3F4F6", "kode dan kepala tabel"),
]


def luminance(hex_color: str) -> float:
    h = hex_color.lstrip("#")[:6]
    rgb = [int(h[i : i + 2], 16) / 255 for i in (0, 2, 4)]
    lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in rgb]
    return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2]


def ratio(fg: str, bg: str) -> float:
    a, b = sorted((luminance(fg), luminance(bg)), reverse=True)
    return round((a + 0.05) / (b + 0.05), 2)


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--json")
    args = p.parse_args()
    tokens = json.loads((ROOT / "design-system/tokens.json").read_text(encoding="utf-8"))
    color = tokens["color"]
    rows = []
    declared = [tuple(x) for x in tokens["contrastChecks"]]
    for kind, pairs, threshold in (
        ("text (deklarasi tokens.json)", declared, 4.5),
        ("text (tambahan QA)", TEXT_PAIRS, 4.5),
        ("non-text", NON_TEXT_PAIRS, 3.0),
    ):
        for fg, bg in pairs:
            for theme in ("dark", "light"):
                r = ratio(color[fg][theme], color[bg][theme])
                rows.append({"kind": kind, "theme": theme, "fg": fg, "bg": bg, "ratio": r, "threshold": threshold, "pass": r >= threshold})
    for fg, bg in INFO_PAIRS:
        for theme in ("dark", "light"):
            r = ratio(color[fg][theme], color[bg][theme])
            rows.append({"kind": "info (dekoratif)", "theme": theme, "fg": fg, "bg": bg, "ratio": r, "threshold": None, "pass": None})
    for fg, bg, what in PAPER:
        r = ratio(fg, bg)
        rows.append({"kind": "report paper", "theme": "paper", "fg": f"{fg} ({what})", "bg": bg, "ratio": r, "threshold": 4.5, "pass": r >= 4.5})
    failed = [r for r in rows if r["pass"] is False]
    for r in rows:
        mark = "INFO " if r["pass"] is None else "OK   " if r["pass"] else "GAGAL"
        print(f"{mark} {r['kind']:28} {r['theme']:5} {r['fg']:38} on {r['bg']:16} {r['ratio']:>5}:1 (≥{r['threshold']})")
    print(f"{len(rows)} pasangan, {len(failed)} di bawah ambang")
    if args.json:
        Path(args.json).write_text(json.dumps({"pairs": rows, "failed": len(failed)}, indent=1), encoding="utf-8")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
