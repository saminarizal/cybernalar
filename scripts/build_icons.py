"""Bangun set ikon Avalonia dari SVG yang diekspor dari komponen Icon/* di Figma.

Sumber: design-system/icons/*.svg (garis 1,75 px, ujung membulat, kotak 24×24).
Keluaran: src/CyberNalar.Desktop/Styles/Icons.g.axaml (StreamGeometry "Icon.<nama>").

    python scripts/build_icons.py          # tulis ulang
    python scripts/build_icons.py --check  # gagal bila tidak sinkron
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "design-system" / "icons"
OUT = ROOT / "src" / "CyberNalar.Desktop" / "Styles" / "Icons.g.axaml"
PATH_D = re.compile(r'<path[^>]*\sd="([^"]+)"')


def render() -> str:
    lines = [
        "<!-- DIHASILKAN oleh scripts/build_icons.py dari design-system/icons/*.svg. Jangan disunting manual. -->",
        '<ResourceDictionary xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
    ]
    for svg in sorted(SOURCE.glob("*.svg")):
        text = svg.read_text(encoding="utf-8")
        if 'viewBox="0 0 24 24"' not in text or "<path" not in text:
            raise ValueError(f"{svg.name}: harus SVG 24×24 berisi path")
        data = " ".join(PATH_D.findall(text))
        lines.append(f'  <StreamGeometry x:Key="Icon.{svg.stem}">{data}</StreamGeometry>')
    lines.append("</ResourceDictionary>")
    return "\n".join(lines) + "\n"


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)
    text = render()
    if args.check:
        if not OUT.exists() or OUT.read_text(encoding="utf-8") != text:
            print("Icons.g.axaml tidak sinkron (jalankan scripts/build_icons.py).", file=sys.stderr)
            return 1
        print("Ikon sinkron.")
        return 0
    OUT.write_text(text, encoding="utf-8", newline="\n")
    print(f"{text.count('StreamGeometry x:Key')} ikon ditulis.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
