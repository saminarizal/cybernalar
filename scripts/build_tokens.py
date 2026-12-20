"""Bangun design token CyberNalar → resource Avalonia (tema gelap/terang, dimensi, tipografi).

Sumber: design-system/tokens.json (diekspor dari variabel dan style Figma).
Keluaran (jangan disunting manual):
    src/CyberNalar.Desktop/Styles/Tokens.g.axaml      warna per tema, spasi, radius, ukuran (durasi motion dipakai langsung di gaya kontrol)
    src/CyberNalar.Desktop/Styles/Typography.g.axaml  kelas teks (h1, body, label, code, ...) dan elevasi

Juga memeriksa kontras WCAG 2.1 AA (≥ 4,5:1) untuk pasangan di "contrastChecks" pada kedua tema.

    python scripts/build_tokens.py          # tulis ulang berkas turunan
    python scripts/build_tokens.py --check  # gagal bila berkas turunan tidak sinkron atau kontras < AA
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "design-system" / "tokens.json"
STYLES = ROOT / "src" / "CyberNalar.Desktop" / "Styles"
TOKENS_OUT = STYLES / "Tokens.g.axaml"
TYPO_OUT = STYLES / "Typography.g.axaml"
AA = 4.5
HEX = re.compile(r"^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$")
HEADER = "<!-- DIHASILKAN oleh scripts/build_tokens.py dari design-system/tokens.json. Jangan disunting manual. -->"
NS = 'xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"'


def luminance(hex_color: str) -> float:
    channels = [int(hex_color[i : i + 2], 16) / 255 for i in (1, 3, 5)]
    lin = [c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4 for c in channels]
    return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2]


def contrast(a: str, b: str) -> float:
    hi, lo = sorted((luminance(a), luminance(b)), reverse=True)
    return (hi + 0.05) / (lo + 0.05)


def pascal(path: str) -> str:
    """'bg/critical-bg' → 'Bg.CriticalBg'."""
    return ".".join("".join(w[:1].upper() + w[1:] for w in seg.split("-")) for seg in path.split("/"))


def avalonia_color(hex_color: str) -> str:
    """Figma #RRGGBBAA → Avalonia #AARRGGBB."""
    h = hex_color.upper()
    return h if len(h) == 7 else "#" + h[7:9] + h[1:7]


def number(v: float) -> str:
    return str(int(v)) if float(v).is_integer() else f"{v:g}"


def contrast_failures(tokens: dict) -> list[str]:
    failures = []
    for mode in ("dark", "light"):
        for fg, bg in tokens["contrastChecks"]:
            a, b = tokens["color"][fg][mode], tokens["color"][bg][mode]
            ratio = contrast(a[:7], b[:7])
            if ratio < AA:
                failures.append(f"[{mode}] {fg} {a} di atas {bg} {b}: {ratio:.2f} < {AA}")
    return failures


def render_tokens(t: dict) -> str:
    out = [HEADER, f"<ResourceDictionary {NS}>", "  <ResourceDictionary.ThemeDictionaries>"]
    for key, mode in (("Dark", "dark"), ("Light", "light")):
        out.append(f'    <ResourceDictionary x:Key="{key}">')
        for name, modes in t["color"].items():
            value = modes[mode]
            if not HEX.match(value):
                raise ValueError(f"color/{name}: bukan warna heksadesimal: {value}")
            c = avalonia_color(value)
            out.append(f'      <Color x:Key="Color.{pascal(name)}">{c}</Color>')
            out.append(f'      <SolidColorBrush x:Key="Brush.{pascal(name)}" Color="{c}" />')
        out.append("    </ResourceDictionary>")
    out.append("  </ResourceDictionary.ThemeDictionaries>")
    for group, prefix in (("spacing", "Space"), ("size", "Size"), ("stroke", "Stroke")):
        for name, value in t[group].items():
            out.append(f'  <x:Double x:Key="{prefix}.{pascal(name)}">{number(value)}</x:Double>')
    for name, value in t["spacing"].items():
        out.append(f'  <Thickness x:Key="Pad.{pascal(name)}">{number(value)}</Thickness>')
    for name, value in t["radius"].items():
        out.append(f'  <CornerRadius x:Key="Radius.{pascal(name)}">{number(value)}</CornerRadius>')
    out.append("</ResourceDictionary>")
    return "\n".join(out) + "\n"


def render_typography(t: dict) -> str:
    out = [HEADER, f"<Styles {NS}>"]
    for name, s in t["typography"].items():
        family = "{DynamicResource Font.Mono}" if "Mono" in s["family"] else "{DynamicResource Font.Sans}"
        for control in ("TextBlock", "SelectableTextBlock"):
            out += [
                f'  <Style Selector="{control}.{name}">',
                f'    <Setter Property="FontFamily" Value="{family}" />',
                f'    <Setter Property="FontSize" Value="{number(s["size"])}" />',
                f'    <Setter Property="FontWeight" Value="{s["weight"]}" />',
                f'    <Setter Property="LineHeight" Value="{number(s["lineHeight"])}" />',
                f'    <Setter Property="LetterSpacing" Value="{number(s["letterSpacing"])}" />',
                "  </Style>",
            ]
    for level, shadows in t["elevation"].items():
        value = ", ".join(f"0 {number(y)} {number(blur)} 0 #{round(a * 255):02X}000000" for _, y, blur, a in shadows)
        out += [f'  <Style Selector="Border.elevation-{level}">', f'    <Setter Property="BoxShadow" Value="{value}" />', "  </Style>"]
    out.append("</Styles>")
    return "\n".join(out) + "\n"


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)

    tokens = json.loads(SOURCE.read_text(encoding="utf-8"))
    failures = contrast_failures(tokens)
    if failures:
        print("Kontras di bawah WCAG AA:\n  " + "\n  ".join(failures), file=sys.stderr)
        return 1

    outputs = {TOKENS_OUT: render_tokens(tokens), TYPO_OUT: render_typography(tokens)}
    if args.check:
        stale = [str(p.relative_to(ROOT)) for p, text in outputs.items() if not p.exists() or p.read_text(encoding="utf-8") != text]
        if stale:
            print("Berkas token tidak sinkron (jalankan scripts/build_tokens.py):\n  " + "\n  ".join(stale), file=sys.stderr)
            return 1
        print("Design token sinkron; semua pasangan kontras ≥ AA pada kedua tema.")
        return 0

    for path, text in outputs.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")
    print(f"{len(tokens['color'])} warna × 2 tema dan {len(tokens['typography'])} gaya teks ditulis; kontras ≥ AA.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
