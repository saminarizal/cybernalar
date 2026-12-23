"""Bangun aset merek turunan dari logo resmi CyberNalar.

Logo resmi di assets/brand/original/ TIDAK PERNAH diubah. Skrip ini hanya:
  1. memotong ruang kosong di sekitar logo horizontal (bentuk, warna, tipografi tetap);
  2. membuat latar luar ikon aplikasi transparan (kanvas #E6EDF2 di luar kotak membulat),
     agar ikon tidak tampil sebagai kotak terang di taskbar/Dock;
  3. mengubah ukuran (resampling LANCZOS) untuk kebutuhan UI dan ikon.

Pemakaian:
    uv run --with pillow --with numpy --with scipy python scripts/build_brand_assets.py
    uv run --with pillow --with numpy --with scipy python scripts/build_brand_assets.py --check
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parents[1]
ORIGINAL = ROOT / "assets" / "brand" / "original"
DERIVED = ROOT / "assets" / "brand" / "derived"

# Warna diambil dari piksel logo resmi (lihat design-system/tokens.json).
NAVY = np.array([0x0B, 0x16, 0x26], dtype=np.float64)
ICON_CANVAS = np.array([0xE6, 0xED, 0xF2], dtype=np.float64)


def _sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def trim(img: Image.Image, background: tuple[int, int, int], margin: int) -> Image.Image:
    """Potong ruang kosong berwarna `background` di sekitar konten, sisakan `margin` piksel."""
    arr = np.asarray(img.convert("RGB")).astype(np.int16)
    diff = np.abs(arr - np.array(background, dtype=np.int16)).sum(axis=2)
    ys, xs = np.nonzero(diff > 24)
    top, bottom = max(int(ys.min()) - margin, 0), min(int(ys.max()) + margin + 1, arr.shape[0])
    left, right = max(int(xs.min()) - margin, 0), min(int(xs.max()) + margin + 1, arr.shape[1])
    return img.convert("RGB").crop((left, top, right, bottom))


def background_to_alpha(img: Image.Image, background: tuple[int, int, int]) -> Image.Image:
    """Jadikan latar polos logo transparan tanpa mengubah tampilan logo di atas latar itu.

    Setiap piksel dianggap campuran warna logo dan warna latar (color-to-alpha): alfa terkecil yang membuat
    warna logo tetap dalam rentang 0..255 dipilih, lalu warna asli logo dipulihkan. Bila dikomposisikan di atas
    `background`, hasilnya sama dengan logo resmi; di atas warna lain, tidak ada kotak latar yang terlihat.
    """
    rgb = np.asarray(img.convert("RGB")).astype(np.float64) / 255.0
    bg = np.array(background, dtype=np.float64) / 255.0
    with np.errstate(divide="ignore", invalid="ignore"):
        up = np.where(rgb > bg, (rgb - bg) / (1.0 - bg), 0.0)
        down = np.where(rgb < bg, (bg - rgb) / bg, 0.0)
    alpha = np.clip(np.nan_to_num(np.maximum(up, down)).max(axis=2), 0.0, 1.0)
    safe = np.where(alpha > 0, alpha, 1.0)[..., None]
    color = np.clip((rgb - (1.0 - alpha[..., None]) * bg) / safe, 0.0, 1.0)
    out = np.dstack([color, alpha]) * 255.0
    return Image.fromarray(np.round(out).astype(np.uint8), "RGBA")


def icon_with_transparent_canvas(img: Image.Image) -> Image.Image:
    """Ganti kanvas terang di luar kotak membulat dengan transparansi.

    Piksel di luar kotak (dan cincin antialias tepinya) berada pada garis warna kanvas→navy.
    Wilayah itu ditemukan dengan flood fill dari pojok; isi kotak tidak tersentuh.
    """
    rgb = np.asarray(img.convert("RGB")).astype(np.float64)
    axis = NAVY - ICON_CANVAS
    t = ((rgb - ICON_CANVAS) @ axis) / float(axis @ axis)  # 0 = kanvas, 1 = navy
    t = np.clip(t, 0.0, 1.0)
    candidate = t < 0.98
    labels, _ = ndimage.label(candidate)
    h, w = t.shape
    corner_labels = {labels[0, 0], labels[0, w - 1], labels[h - 1, 0], labels[h - 1, w - 1]} - {0}
    outer = np.isin(labels, list(corner_labels))

    out = np.dstack([rgb, np.full((h, w), 255.0)])
    out[outer, :3] = NAVY
    out[outer, 3] = np.round(t[outer] * 255.0)
    return Image.fromarray(out.astype(np.uint8), "RGBA")


def build(target_root: Path) -> dict[str, str]:
    derived = target_root / "assets" / "brand" / "derived"
    brand = target_root / "src" / "CyberNalar.Desktop" / "Assets" / "Brand"
    for d in (derived, brand):
        d.mkdir(parents=True, exist_ok=True)

    # Latar logo horizontal dijadikan transparan agar logo menyatu dengan permukaan tempatnya
    # (sidebar, splash, laporan, website) dan tidak tampil sebagai kotak berwarna lain (revisi 2026-12-23).
    horiz_dark = background_to_alpha(trim(Image.open(ORIGINAL / "Logo Desktop.png"), (0x0B, 0x16, 0x26), margin=24),
                                     (0x0B, 0x16, 0x26))
    horiz_light = background_to_alpha(trim(Image.open(ORIGINAL / "Logo Desktop Terang.png"), (0xFF, 0xFF, 0xFF), margin=24),
                                      (0xFF, 0xFF, 0xFF))
    icon = icon_with_transparent_canvas(Image.open(ORIGINAL / "Logo Aplikasi.png"))

    outputs: dict[Path, Image.Image] = {
        derived / "logo-horizontal-dark.png": horiz_dark,
        derived / "logo-horizontal-light.png": horiz_light,
        derived / "app-icon-1024.png": icon.resize((1024, 1024), Image.Resampling.LANCZOS),
        # UI Avalonia: lebar 560 px cukup untuk lockup 168 px di sidebar dan 240 px di splash pada layar 2x.
        brand / "logo-horizontal-dark.png": horiz_dark.resize(
            (560, round(560 * horiz_dark.height / horiz_dark.width)), Image.Resampling.LANCZOS
        ),
        brand / "logo-horizontal-light.png": horiz_light.resize(
            (560, round(560 * horiz_light.height / horiz_light.width)), Image.Resampling.LANCZOS
        ),
        brand / "app-icon-256.png": icon.resize((256, 256), Image.Resampling.LANCZOS),
    }
    for path, image in outputs.items():
        image.save(path, format="PNG")
    # Ikon paket distribusi dari ikon resmi yang sama: .ico (Windows: exe, installer, pintasan) dan
    # .icns (bundle macOS). Hanya resampling, tanpa perubahan bentuk.
    big = icon.resize((1024, 1024), Image.Resampling.LANCZOS)
    ico, icns = derived / "cybernalar.ico", derived / "cybernalar.icns"
    big.save(ico, format="ICO", sizes=[(s, s) for s in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
    big.save(icns, format="ICNS")
    app_ico = brand / "cybernalar.ico"
    app_ico.write_bytes(ico.read_bytes())
    outputs.update({ico: big, icns: big, app_ico: big})
    return {str(p.relative_to(target_root)).replace("\\", "/"): _sha256(p) for p in outputs}


def _pixels(path: Path) -> np.ndarray:
    img = Image.open(path)
    if path.suffix == ".ico":
        img.size = (256, 256)  # bandingkan resolusi terbesar
    return np.asarray(img.convert("RGBA"))


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="bandingkan piksel turunan yang ter-commit")
    args = parser.parse_args(argv)

    originals = {p.name: _sha256(p) for p in sorted(ORIGINAL.glob("*.png"))}
    if not args.check:
        outputs = build(ROOT)
        manifest = {"originals_sha256": originals, "derived": sorted(outputs)}
        (DERIVED / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        print(f"{len(outputs)} aset turunan ditulis.")
        return 0

    manifest = json.loads((DERIVED / "manifest.json").read_text(encoding="utf-8"))
    if manifest["originals_sha256"] != originals:
        print("Logo asli berubah dari yang tercatat di manifest.json.", file=sys.stderr)
        return 1
    with tempfile.TemporaryDirectory() as tmp:
        fresh = build(Path(tmp))
        bad = [rel for rel in fresh if not np.array_equal(_pixels(Path(tmp) / rel), _pixels(ROOT / rel))]
    if bad:
        print("Aset turunan tidak sinkron:\n  " + "\n  ".join(bad), file=sys.stderr)
        return 1
    print("Aset merek sinkron.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
