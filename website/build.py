"""Membangun website statis CyberNalar ke website/dist.

    uv run --no-project --with markdown python website/build.py [--release website/data/release.json]

Sumber:
- website/src/layout.html + website/src/pages/*.html (isi tiap halaman; baris pertama komentar JSON meta)
- logo resmi turunan (assets/brand/derived) dan font aplikasi (src/CyberNalar.Desktop/Assets/Fonts, OFL)
- docs/release/*.md dan docs/release/notes/*.md (dokumentasi unduhan dan catatan rilis, dirender dari Markdown)
- website/data/release.json: manifest rilis dari CI (tools/release/release_manifest.py) + status terbit.
  Tanpa berkas ini halaman Unduhan menyatakan belum ada rilis. Tautan unduhan hanya dibuat bila
  "published": true, karena URL rilis GitHub baru ada setelah rilis diterbitkan.
"""

from __future__ import annotations

import argparse
import html
import json
import re
import shutil
from pathlib import Path

import markdown

import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools" / "release"))
from version import read_version  # noqa: E402  versi produk dari Directory.Build.props

ROOT = Path(__file__).resolve().parents[1]
SITE = ROOT / "website"
SRC = SITE / "src"
REPO = "https://github.com/saminarizal/cybernalar"
NAV = [
    ("index", "Beranda"), ("features", "Fitur"), ("how-it-works", "Cara kerja"), ("research", "Riset"),
    ("downloads", "Unduhan"), ("docs", "Dokumentasi"), ("release-notes", "Catatan rilis"),
    ("security", "Keamanan & privasi"), ("about", "Tentang"),
]
META = re.compile(r"^<!--\s*(\{.*?\})\s*-->\s*", re.S)


def esc(v: object) -> str:
    return html.escape(str(v), quote=True)


def md(path: Path, repo_ref: str) -> str:
    text = path.read_text(encoding="utf-8")
    out = markdown.markdown(text, extensions=["tables", "fenced_code", "sane_lists"])
    # Tautan relatif ke berkas repo (docs/..., verify.md) diarahkan ke GitHub pada commit rilis.
    def fix(m: re.Match[str]) -> str:
        href = m.group(1)
        if href.startswith(("http", "#", "mailto:")):
            return m.group(0)
        base = "docs/release/" if not href.startswith(("docs/", "engines/", "tools/")) else ""
        return f'href="{REPO}/blob/{repo_ref}/{base}{href}"'
    return re.sub(r'href="([^"]+)"', fix, out)


def shot(name: str, alt: str, caption: str = "", eager: bool = False) -> str:
    load = 'fetchpriority="high"' if eager else 'loading="lazy"'
    cap = f"<figcaption>{caption}</figcaption>" if caption else ""
    return (f'<figure class="shot"><img class="th-light" src="assets/shots/{name}-light.webp" alt="{esc(alt)}" width="1440" '
            f'height="900" {load} decoding="async"><img class="th-dark" src="assets/shots/{name}-dark.webp" alt="" '
            f'aria-hidden="true" width="1440" height="900" loading="lazy" decoding="async">{cap}</figure>')


def human_size(n: int) -> str:
    return f"{n / 1_048_576:.1f} MB" if n >= 1_048_576 else f"{n / 1024:.0f} KB"


def downloads(release: dict | None) -> str:
    if not release:
        return '<p class="note">Belum ada berkas rilis yang dibangun dan diverifikasi CI.</p>'
    v, tag = release["version"], f'v{release["version"]}'
    published = bool(release.get("published"))
    rows = []
    for f in release["files"]:
        label = {"installer": f.get("platform") or "", "sbom": f"SBOM CycloneDX ({f.get('platform')})",
                 "engine-manifest": f"Manifest engine ({f.get('platform')})", "checksums": "Checksum SHA-256"}.get(f["kind"], f["kind"])
        name = esc(f["name"])
        link = f'<a href="{REPO}/releases/download/{tag}/{name}">{name}</a>' if published else name
        rows.append(f'<tr class="k-{esc(f["kind"])}"><td>{esc(label)}</td><td class="fname">{link}</td>'
                    f'<td>{human_size(f["size"])}</td><td><code class="hash">{esc(f["sha256"])}</code></td></tr>')
    status = (f'<p class="status ok">Diterbitkan sebagai pra-rilis di <a href="{REPO}/releases/tag/{tag}">GitHub Releases</a>.</p>'
              if published else
              '<p class="status wait">Berkas di bawah sudah dibangun dan diuji oleh CI, tetapi rilis <strong>belum diterbitkan</strong>. '
              'Tautan unduhan muncul di sini setelah rilis disetujui dan diterbitkan.</p>')
    sums = "".join(f'{esc(f["sha256"])}  {esc(f["name"])}\n' for f in release["files"] if f["kind"] != "checksums")
    return (f'{status}<p class="meta-line">Versi {esc(v)}, commit <a href="{REPO}/commit/{esc(release["commit"])}"><code>{esc(release["commit"][:12])}</code></a>, '
            f'dibangun oleh <a href="{REPO}/actions/runs/{esc(release["workflow_run"])}">workflow run {esc(release["workflow_run"])}</a>.</p>'
            f'<div class="scroll"><table class="files"><thead><tr><th>Untuk</th><th>Berkas</th><th>Ukuran</th><th>SHA-256</th></tr></thead>'
            f'<tbody>{"".join(rows)}</tbody></table></div>'
            f'<details class="sums"><summary>Isi SHA256SUMS.txt</summary><pre><code>{sums}</code></pre>'
            f'<button type="button" class="btn copy" data-copy="sums">Salin</button></details>')


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--release", type=Path, default=SITE / "data" / "release.json")
    p.add_argument("--out", type=Path, default=SITE / "dist")
    a = p.parse_args(argv)
    release = json.loads(a.release.read_text(encoding="utf-8")) if a.release.exists() else None
    ref = release["commit"] if release else "main"
    out: Path = a.out
    if out.exists():
        shutil.rmtree(out)
    shutil.copytree(SRC / "assets", out / "assets")
    (out / "assets" / "fonts").mkdir(exist_ok=True)
    fonts = ROOT / "src" / "CyberNalar.Desktop" / "Assets" / "Fonts"
    for f in ("Inter-Regular.ttf", "Inter-Medium.ttf", "Inter-SemiBold.ttf", "JetBrainsMono-Regular.ttf",
              "OFL-Inter.txt", "OFL-JetBrainsMono.txt"):
        shutil.copy2(fonts / f, out / "assets" / "fonts" / f)
    brand = ROOT / "assets" / "brand" / "derived"
    for f in ("logo-horizontal-dark.png", "logo-horizontal-light.png", "app-icon-1024.png"):
        shutil.copy2(brand / f, out / "assets" / f)

    blocks = {
        "{{downloads}}": downloads(release),
        "{{version}}": esc(release["version"] if release else read_version()[0]),
        "{{doc:install-windows}}": md(ROOT / "docs/release/install-windows.md", ref),
        "{{doc:install-macos}}": md(ROOT / "docs/release/install-macos.md", ref),
        "{{doc:verify}}": md(ROOT / "docs/release/verify.md", ref),
        "{{notes}}": "".join(f'<article class="note-md" id="{esc(n.stem)}">{md(n, ref)}</article>'
                             for n in sorted((ROOT / "docs/release/notes").glob("v*.md"), reverse=True)),
        "{{repo}}": REPO,
        "{{ref}}": esc(ref),
    }
    layout = (SRC / "layout.html").read_text(encoding="utf-8")
    for page, label in NAV:
        raw = (SRC / "pages" / f"{page}.html").read_text(encoding="utf-8")
        m = META.match(raw)
        meta = json.loads(m.group(1)) if m else {}
        body = raw[m.end():] if m else raw
        def expand(s: re.Match[str]) -> str:
            cap = s.group(3)
            return shot(s.group(1), s.group(2), cap.removesuffix(" eager"), cap.endswith(" eager"))
        body = re.sub(r"\{\{shot:(\w+)\|([^|}]*)\|?([^}]*)\}\}", expand, body)
        for k, v in blocks.items():
            body = body.replace(k, v)
        nav = "".join(f'<a href="{p}.html"{" aria-current=page" if p == page else ""}>{esc(lab)}</a>' for p, lab in NAV)
        html_out = (layout.replace("{{title}}", esc(meta.get("title", label)))
                    .replace("{{description}}", esc(meta.get("description", "")))
                    .replace("{{nav}}", nav).replace("{{content}}", body).replace("{{repo}}", REPO)
                    .replace("{{version}}", blocks["{{version}}"]))
        (out / f"{page}.html").write_text(html_out, encoding="utf-8")
    left = sorted({t for f in out.glob("*.html") for t in re.findall(r"\{\{[^}]+\}\}", f.read_text(encoding="utf-8"))})
    if left:
        raise SystemExit(f"placeholder tidak terisi: {left}")
    broken = []
    for f in out.glob("*.html"):
        for ref in re.findall(r'(?:href|src)="([^"#:]+)(?:#[^"]*)?"', f.read_text(encoding="utf-8")):
            if not (out / ref).exists():
                broken.append(f"{f.name}: {ref}")
    if broken:
        raise SystemExit("tautan internal rusak:\n  " + "\n  ".join(broken))
    print(f"{len(NAV)} halaman ditulis ke {out}; tautan internal diperiksa")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
