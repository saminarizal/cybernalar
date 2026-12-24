"""Membangun website statis CyberNalar (Indonesia di akar, Inggris di /en/) ke website/dist.

    uv run --no-project --with markdown python website/build.py [--release website/data/release.json]

Sumber:
- website/src/layout.html + website/src/pages/{id,en}/*.html (isi tiap halaman; baris pertama komentar JSON meta)
- logo resmi turunan (assets/brand/derived) dan font aplikasi (src/CyberNalar.Desktop/Assets/Fonts, OFL)
- docs/release/*.md dan docs/release/notes/*.md (Indonesia), docs/release/en/*.md dan docs/release/notes/en/*.md
  (Inggris): dokumentasi unduhan dan catatan rilis, dirender dari Markdown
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
import sys
from pathlib import Path

import markdown

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools" / "release"))
from version import read_version  # noqa: E402  versi produk dari Directory.Build.props

ROOT = Path(__file__).resolve().parents[1]
SITE = ROOT / "website"
SRC = SITE / "src"
REPO = "https://github.com/saminarizal/cybernalar"
PAGES = ["index", "features", "how-it-works", "research", "downloads", "docs", "release-notes", "security", "about"]
META = re.compile(r"^<!--\s*(\{.*?\})\s*-->\s*", re.S)

# Teks antarmuka website per bahasa. Isi halaman ada di src/pages/<lang>/.
LANGS: dict[str, dict] = {
    "id": {
        "dir": "", "base": "", "docs": ROOT / "docs/release", "notes": ROOT / "docs/release/notes",
        "nav": ["Beranda", "Fitur", "Cara kerja", "Riset", "Unduhan", "Dokumentasi", "Catatan rilis",
                "Keamanan", "Tentang"],
        "t": {
            "search": "Website resmi CyberNalar, aplikasi desktop asesmen keamanan aplikasi berbantuan AI yang "
                      "memisahkan hasil alat, hipotesis AI, dan keputusan analis. Tersedia dalam bahasa Indonesia "
                      "dan Inggris: fitur, cara kerja, riset, unduhan dengan checksum SHA-256, dokumentasi "
                      "instalasi, catatan rilis, serta keamanan dan privasi.",
            "skip": "Langsung ke isi", "home_label": "CyberNalar, beranda", "nav_label": "Navigasi utama",
            "lang_label": "English version of this page", "lang_short": "EN",
            "theme_label": "Ganti tema", "theme_auto": "Tema: otomatis",
            "menu": "Menu", "menu_label": "Buka menu navigasi", "cta": "Unduh",
            "foot_license": "Kode berlisensi Apache-2.0. Nama dan logo CyberNalar tidak termasuk dalam lisensi kode.",
            "foot_version": "Versi saat ini:", "prerelease": "pra-rilis",
            "foot_source": "Kode sumber di GitHub", "foot_report": "Laporkan kerentanan",
            "foot_thesis": "Bagian dari tesis XAI-VD, Magister Teknologi Informasi, Universitas Bina Sarana Informatika.",
            "foot_fonts": 'Font Inter dan JetBrains Mono di bawah <a href="{{base}}assets/fonts/OFL-Inter.txt">SIL Open Font License</a>.',
        },
        "dl": {
            "none": "Belum ada berkas rilis yang dibangun dan diverifikasi CI.",
            "sbom": "SBOM CycloneDX ({p})", "manifest": "Manifest engine ({p})", "sums": "Checksum SHA-256",
            "published": 'Diterbitkan sebagai {ch} di <a href="{url}">GitHub Releases</a>.',
            "ch_pre": "pra-rilis", "ch_stable": "rilis stabil",
            "up_label": "Informasi versi dan pembaruan",
            "up_now": "Versi sekarang: <strong>{v}</strong>, <span class=\"nw\">{ch}</span><span class=\"up-date\">, terbit <span class=\"nw\">{date}</span></span>",
            "up_now_wait": "Versi sekarang: <strong>{v}</strong>, belum terbit.",
            "up_last": "Pembaruan {date}:", "up_all": "Semua pembaruan",
            "up_head": "Pembaruan sejak rilis", "up_none": "Belum ada pembaruan sejak rilis terakhir.",
            "get_win": "Unduh untuk Windows", "get_mac": "Unduh untuk macOS",
            "get_all": "Lihat unduhan", "get_wait": "Versi {v} sudah dibangun dan diuji CI tetapi belum terbit.",
            "get_ver": "Versi {v}, {ch}, terbit {date}.",
            "get_count": "Diunduh {total} kali dari GitHub (Windows {win}, macOS {mac}), dibaca {checked}. "
                         "Angka ini termasuk unduhan untuk verifikasi rilis.",
            "get_note": 'Paket belum ditandatangani. Lihat <a href="docs.html">cara memasang</a> dan '
                        '<a href="downloads.html">semua berkas dengan checksum</a>.',
            "time_sep": ".", "months": ["Januari", "Februari", "Maret", "April", "Mei", "Juni", "Juli", "Agustus", "September",
                       "Oktober", "November", "Desember"],
            "waiting": "Berkas di bawah sudah dibangun dan diuji oleh CI, tetapi rilis <strong>belum diterbitkan</strong>. "
                       "Tautan unduhan muncul di sini setelah rilis disetujui dan diterbitkan.",
            "meta": 'Versi {v}, commit {commit}, dibangun oleh <a href="{run_url}">workflow run {run}</a>.',
            "cols": ("Untuk", "Berkas", "Ukuran", "SHA-256"), "sums_file": "Isi SHA256SUMS.txt", "copy": "Salin",
        },
    },
    "en": {
        "dir": "en", "base": "../", "docs": ROOT / "docs/release/en", "notes": ROOT / "docs/release/notes/en",
        "nav": ["Home", "Features", "How it works", "Research", "Downloads", "Docs", "Release notes",
                "Security", "About"],
        "t": {
            "search": "Official website of CyberNalar, an AI-assisted application security assessment desktop app "
                      "that keeps tool results, AI hypotheses, and analyst decisions apart. Available in Indonesian "
                      "and English: features, how it works, research, downloads with SHA-256 checksums, "
                      "installation guides, release notes, and security and privacy.",
            "skip": "Skip to content", "home_label": "CyberNalar, home", "nav_label": "Main navigation",
            "lang_label": "Versi bahasa Indonesia halaman ini", "lang_short": "ID",
            "theme_label": "Change theme", "theme_auto": "Theme: auto",
            "menu": "Menu", "menu_label": "Open the navigation menu", "cta": "Download",
            "foot_license": "Code licensed under Apache-2.0. The CyberNalar name and logo are not covered by the code license.",
            "foot_version": "Current version:", "prerelease": "pre-release",
            "foot_source": "Source code on GitHub", "foot_report": "Report a vulnerability",
            "foot_thesis": "Part of the XAI-VD thesis, Master of Information Technology, Universitas Bina Sarana Informatika.",
            "foot_fonts": 'Inter and JetBrains Mono fonts under the <a href="{{base}}assets/fonts/OFL-Inter.txt">SIL Open Font License</a>.',
        },
        "dl": {
            "none": "No release files have been built and verified by CI yet.",
            "sbom": "CycloneDX SBOM ({p})", "manifest": "Engine manifest ({p})", "sums": "SHA-256 checksums",
            "published": 'Published as a {ch} on <a href="{url}">GitHub Releases</a>.',
            "ch_pre": "pre-release", "ch_stable": "stable release",
            "up_label": "Version and update information",
            "up_now": "Current version: <strong>{v}</strong>, <span class=\"nw\">{ch}</span><span class=\"up-date\">, published <span class=\"nw\">{date}</span></span>",
            "up_now_wait": "Current version: <strong>{v}</strong>, not published yet.",
            "up_last": "Update {date}:", "up_all": "All updates",
            "up_head": "Updates since the release", "up_none": "No updates since the last release.",
            "get_win": "Download for Windows", "get_mac": "Download for macOS",
            "get_all": "See downloads", "get_wait": "Version {v} is built and tested by CI but not published yet.",
            "get_ver": "Version {v}, {ch}, published {date}.",
            "get_count": "Downloaded {total} times from GitHub (Windows {win}, macOS {mac}), read {checked}. "
                         "This count includes downloads made to verify the release.",
            "get_note": 'The packages are not signed yet. See <a href="docs.html">how to install</a> and '
                        '<a href="downloads.html">all files with checksums</a>.',
            "time_sep": ":", "months": ["January", "February", "March", "April", "May", "June", "July", "August", "September",
                       "October", "November", "December"],
            "waiting": "The files below have been built and tested by CI, but the release <strong>is not published yet</strong>. "
                       "Download links appear here once the release is approved and published.",
            "meta": 'Version {v}, commit {commit}, built by <a href="{run_url}">workflow run {run}</a>.',
            "cols": ("For", "File", "Size", "SHA-256"), "sums_file": "Contents of SHA256SUMS.txt", "copy": "Copy",
        },
    },
}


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


def shot(base: str, name: str, alt: str, caption: str = "", eager: bool = False) -> str:
    load = 'fetchpriority="high"' if eager else 'loading="lazy"'
    cap = f"<figcaption>{caption}</figcaption>" if caption else ""
    return (f'<figure class="shot"><img class="th-light" src="{base}assets/shots/{name}-light.webp" alt="{esc(alt)}" '
            f'width="1440" height="900" {load} decoding="async"><img class="th-dark" '
            f'src="{base}assets/shots/{name}-dark.webp" alt="" aria-hidden="true" width="1440" height="900" '
            f'loading="lazy" decoding="async">{cap}</figure>')


def human_size(n: int) -> str:
    return f"{n / 1_048_576:.1f} MB" if n >= 1_048_576 else f"{n / 1024:.0f} KB"


def downloads(release: dict | None, t: dict) -> str:
    if not release:
        return f'<p class="note">{t["none"]}</p>'
    v, tag = release["version"], f'v{release["version"]}'
    published = bool(release.get("published"))
    rows = []
    for f in release["files"]:
        p = f.get("platform") or ""
        label = {"installer": p, "sbom": t["sbom"].format(p=p), "engine-manifest": t["manifest"].format(p=p),
                 "checksums": t["sums"]}.get(f["kind"], f["kind"])
        name = esc(f["name"])
        link = f'<a href="{REPO}/releases/download/{tag}/{name}">{name}</a>' if published else name
        rows.append(f'<tr class="k-{esc(f["kind"])}"><td>{esc(label)}</td><td class="fname">{link}</td>'
                    f'<td>{human_size(f["size"])}</td><td><code class="hash">{esc(f["sha256"])}</code></td></tr>')
    status = (f'<p class="status ok">{t["published"].format(url=f"{REPO}/releases/tag/{tag}", ch=channel(release, t))}</p>' if published
              else f'<p class="status wait">{t["waiting"]}</p>')
    commit = f'<a href="{REPO}/commit/{esc(release["commit"])}"><code>{esc(release["commit"][:12])}</code></a>'
    meta = t["meta"].format(v=esc(v), commit=commit, run=esc(release["workflow_run"]),
                            run_url=f'{REPO}/actions/runs/{esc(release["workflow_run"])}')
    sums = "".join(f'{esc(f["sha256"])}  {esc(f["name"])}\n' for f in release["files"] if f["kind"] != "checksums")
    head = "".join(f"<th>{c}</th>" for c in t["cols"])
    return (f'{status}<p class="meta-line">{meta}</p>'
            f'<div class="scroll"><table class="files"><thead><tr>{head}</tr></thead>'
            f'<tbody>{"".join(rows)}</tbody></table></div>'
            f'<details class="sums"><summary>{t["sums_file"]}</summary><pre><code>{sums}</code></pre>'
            f'<button type="button" class="btn copy" data-copy="sums">{t["copy"]}</button></details>')


def channel(release: dict | None, t: dict) -> str:
    """'pra-rilis' untuk versi bersufiks (mis. -rc.2), 'rilis stabil' untuk versi tanpa sufiks."""
    return t["ch_pre"] if (release or {}).get("prerelease", True) else t["ch_stable"]


def long_date(iso: str | None, months: list[str], with_time: bool = False, sep: str = ".") -> str:
    if not iso:
        return ""
    m = re.match(r"(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})", iso)
    if not m:
        return esc(iso)
    y, mo, d, hh, mm = m.groups()
    out = f"{int(d)} {months[int(mo) - 1]} {y}"
    return f"{out}, {hh}{sep}{mm} UTC" if with_time else out


def hero_download(release: dict | None, t: dict) -> str:
    """Tombol unduh beranda. Tautan langsung hanya untuk rilis yang terbit; hitungan dari manifest CI."""
    fallback = f'<div class="actions"><a class="btn primary" href="downloads.html">{t["get_all"]}</a>'
    if not release or not release.get("published"):
        wait = f'<p class="get-meta">{t["get_wait"].format(v=esc(release["version"]))}</p>' if release else ""
        return fallback + "</div>" + wait
    tag = f'v{release["version"]}'
    installers = {f["platform"]: f for f in release["files"] if f["kind"] == "installer"}
    buttons = []
    for plat, label in (("Windows x64", t["get_win"]), ("macOS Apple Silicon", t["get_mac"])):
        f = installers.get(plat)
        if f:
            href = f'{REPO}/releases/download/{tag}/{esc(f["name"])}'
            buttons.append(f'<a class="btn primary get" href="{href}"><span>{label}</span>'
                           f'<small>{esc(plat.split(" ", 1)[1])}, {human_size(f["size"])}</small></a>')
    lines = [t["get_ver"].format(v=esc(release["version"]), date=long_date(release.get("published_at"), t["months"]),
                              ch=channel(release, t))]
    counts = {p: f.get("downloads") for p, f in installers.items()}
    if counts and all(isinstance(c, int) for c in counts.values()):
        lines.append(t["get_count"].format(
            total=sum(counts.values()), win=counts.get("Windows x64", 0), mac=counts.get("macOS Apple Silicon", 0),
            checked=long_date(release.get("downloads_checked_at"), t["months"], with_time=True, sep=t["time_sep"])))
    lines.append(t["get_note"])
    return (f'<div class="actions">{"".join(buttons)}</div>'
            f'<p class="get-meta">{" ".join(lines)}</p>')


def load_updates() -> list[dict]:
    path = SITE / "data" / "updates.json"
    if not path.exists():
        return []
    entries = json.loads(path.read_text(encoding="utf-8")).get("entries", [])
    return sorted(entries, key=lambda e: e["date"], reverse=True)


def update_bar(release: dict | None, version: str, updates: list[dict], code: str, t: dict) -> str:
    """Bilah atas: versi sekarang (dari manifest rilis) dan pembaruan terakhir (dari data/updates.json)."""
    if release and release.get("published"):
        now = t["up_now"].format(v=esc(version), date=long_date(release.get("published_at"), t["months"]),
                                 ch=channel(release, t))
    else:
        now = t["up_now_wait"].format(v=esc(version))
    last = ""
    if updates:
        e = updates[0]
        last = (f' <span class="up-last"><span>{t["up_last"].format(date=long_date(e["date"] + "T00:00", t["months"]))}</span> '
                f'<a href="{esc(e[code]["href"])}">{esc(e[code]["text"])}</a></span>')
    anchor = "pembaruan" if code == "id" else "updates"
    return (f'<div class="update-bar" role="region" aria-label="{t["up_label"]}"><div class="wrap">'
            f'<p><span class="up-ver"><span class="up-dot" aria-hidden="true"></span><span>{now}</span></span>{last} '
            f'<a class="up-all" href="release-notes.html#{anchor}">{t["up_all"]}</a></p></div></div>')


def update_list(updates: list[dict], code: str, t: dict) -> str:
    anchor = "pembaruan" if code == "id" else "updates"
    if not updates:
        return f'<section class="note-md" id="{anchor}"><h2>{t["up_head"]}</h2><p>{t["up_none"]}</p></section>'
    items = "".join(f'<li><time datetime="{esc(e["date"])}">{long_date(e["date"] + "T00:00", t["months"])}</time> '
                    f'<a href="{esc(e[code]["href"])}">{esc(e[code]["text"])}</a></li>' for e in updates)
    return f'<section class="note-md" id="{anchor}"><h2>{t["up_head"]}</h2><ul class="updates">{items}</ul></section>'


def version_key(p: Path) -> tuple:
    # v0.1.0-rc.2 > v0.1.0-rc.1; rilis final (tanpa sufiks) di atas kandidatnya.
    m = re.match(r"v(\d+)\.(\d+)\.(\d+)(?:-rc\.(\d+))?$", p.stem)
    if not m:
        return (0, 0, 0, 0)
    a, b, c, rc = m.groups()
    return (int(a), int(b), int(c), int(rc) if rc else 10_000)


def build_lang(code: str, cfg: dict, out_root: Path, release: dict | None, ref: str, version: str,
               updates: list[dict]) -> list[Path]:
    out = out_root / cfg["dir"] if cfg["dir"] else out_root
    out.mkdir(parents=True, exist_ok=True)
    base, t = cfg["base"], cfg["t"]
    other = "en" if code == "id" else "id"
    notes = sorted(cfg["notes"].glob("v*.md"), key=version_key, reverse=True)
    blocks = {
        "{{downloads}}": downloads(release, cfg["dl"]),
        "{{hero_download}}": hero_download(release, cfg["dl"]),
        "{{updates}}": update_list(updates, code, cfg["dl"]),
        "{{version}}": esc(version),
        "{{doc:install-windows}}": md(cfg["docs"] / "install-windows.md", ref),
        "{{doc:install-macos}}": md(cfg["docs"] / "install-macos.md", ref),
        "{{doc:verify}}": md(cfg["docs"] / "verify.md", ref),
        "{{notes}}": "".join(f'<article class="note-md" id="{esc(n.stem)}">{md(n, ref)}</article>' for n in notes),
        "{{repo}}": REPO,
        "{{ref}}": esc(ref),
    }
    layout = (SRC / "layout.html").read_text(encoding="utf-8")
    layout = layout.replace("{{update_bar}}", update_bar(release, version, updates, code, cfg["dl"]))
    layout = layout.replace("{{t:prerelease}}", esc(channel(release, cfg["dl"])))
    for key, val in t.items():
        layout = layout.replace("{{t:" + key + "}}", val if key == "foot_fonts" else esc(val))
    written = []
    for page, label in zip(PAGES, cfg["nav"], strict=True):
        raw = (SRC / "pages" / code / f"{page}.html").read_text(encoding="utf-8")
        m = META.match(raw)
        meta = json.loads(m.group(1)) if m else {}
        body = raw[m.end():] if m else raw

        def expand(s: re.Match[str]) -> str:
            cap = s.group(3)
            return shot(base, s.group(1), s.group(2), cap.removesuffix(" eager"), cap.endswith(" eager"))

        body = re.sub(r"\{\{shot:(\w+)\|([^|}]*)\|?([^}]*)\}\}", expand, body)
        for k, v in blocks.items():
            body = body.replace(k, v)
        # Beranda lewat logo dan Unduhan lewat tombol di kepala halaman; sisanya tautan navigasi.
        nav = "".join(f'<a href="{p}.html"{" aria-current=page" if p == page else ""}>{esc(lab)}</a>'
                      for p, lab in zip(PAGES, cfg["nav"], strict=True) if p not in ("index", "downloads"))
        dl_label = dict(zip(PAGES, cfg["nav"], strict=True))["downloads"]
        nav += f'<a class="nav-dl" href="downloads.html"{" aria-current=page" if page == "downloads" else ""}>{esc(dl_label)}</a>'

        alt_href = f"en/{page}.html" if code == "id" else f"../{page}.html"
        html_out = (layout.replace("{{lang}}", code)
                    .replace("{{title}}", esc(meta.get("title", label)))
                    .replace("{{description}}", esc(meta.get("description", "")))
                    .replace("{{nav}}", nav).replace("{{content}}", body)
                    .replace("{{alt_href}}", alt_href).replace("{{alt_lang}}", other)
                    .replace("{{page}}", page).replace("{{repo}}", REPO)
                    .replace("{{version}}", blocks["{{version}}"]).replace("{{base}}", base))
        target = out / f"{page}.html"
        target.write_text(html_out, encoding="utf-8")
        written.append(target)
    return written


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--release", type=Path, default=SITE / "data" / "release.json")
    p.add_argument("--out", type=Path, default=SITE / "dist")
    a = p.parse_args(argv)
    release = json.loads(a.release.read_text(encoding="utf-8")) if a.release.exists() else None
    ref = release["commit"] if release else "main"
    version = release["version"] if release else read_version()[0]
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

    files: list[Path] = []
    updates = load_updates()
    for code, cfg in LANGS.items():
        files += build_lang(code, cfg, out, release, ref, version, updates)

    left = sorted({t for f in files for t in re.findall(r"\{\{[^}]+\}\}", f.read_text(encoding="utf-8"))})
    if left:
        raise SystemExit(f"placeholder tidak terisi: {left}")
    broken = []
    for f in files:
        for href in re.findall(r'(?:href|src)="([^"#:]+)(?:#[^"]*)?"', f.read_text(encoding="utf-8")):
            if not (f.parent / href).resolve().exists():
                broken.append(f"{f.relative_to(out)}: {href}")
    if broken:
        raise SystemExit("tautan internal rusak:\n  " + "\n  ".join(broken))
    print(f"{len(files)} halaman ({len(LANGS)} bahasa) ditulis ke {out}; tautan internal diperiksa")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
