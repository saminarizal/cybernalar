"""Menyusun THIRD-PARTY-NOTICES.txt dan SBOM CycloneDX untuk satu paket rilis.

Sumber data (tidak ada daftar manual):
- Paket NuGet yang benar-benar masuk publish: target `net10.0/<rid>` di project.assets.json aplikasi
  desktop; lisensi dari .nuspec dan berkas LICENSE di folder paket (cache NuGet lokal).
- Runtime .NET mandiri: LICENSE.TXT dan THIRD-PARTY-NOTICES.TXT dari runtime pack untuk RID itu.
- Engine: setiap distribusi di site-packages runtime Python yang dibundel (METADATA + berkas lisensi),
  serta LICENSE.txt CPython.
- Font yang dibundel aplikasi (berkas OFL di Assets/Fonts).

Komponen yang lisensinya tidak dapat dibaca dicetak dengan status "TIDAK DITEMUKAN", dan komponen tanpa
teks lisensi dicetak juga; keduanya membuat skrip keluar dengan kode 2, supaya rilis tidak berjalan dengan
pemberitahuan yang bolong. Paket NuGet yang hanya menyatakan ID SPDX memakai teks standar di licenses/.
"""

from __future__ import annotations

import argparse
import email.parser
import json
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
STANDARD_TEXTS = Path(__file__).resolve().parent / "licenses"  # teks SPDX standar, lihat licenses/README.md
MIT_TEMPLATE_LINE = "Copyright (c) <year> <copyright holders>"
LICENSE_NAMES = re.compile(r"^(licen[cs]e|copying|notice|third-party-notices)(\.(txt|md|rst))?$", re.IGNORECASE)


@dataclass
class Component:
    kind: str  # nuget | pypi | runtime | font
    name: str
    version: str
    license: str
    texts: list[tuple[str, str]] = field(default_factory=list)  # (nama berkas, isi)
    url: str = ""

    @property
    def purl(self) -> str:
        return {"nuget": f"pkg:nuget/{self.name}@{self.version}", "pypi": f"pkg:pypi/{self.name.lower()}@{self.version}"}.get(
            self.kind, ""
        )


def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8", errors="replace").strip()


def standard_text(license_id: str, copyright_text: str, authors: str) -> tuple[str, str] | None:
    """Teks SPDX standar untuk paket yang hanya menyatakan ID lisensi dan tidak membawa berkas lisensi."""
    path = STANDARD_TEXTS / f"{license_id}.txt"
    if " " in license_id or not path.is_file():
        return None
    text = read_text(path)
    if license_id == "MIT":
        holder = copyright_text or (
            f"(pemegang hak cipta tidak dituliskan di paket; penulis paket: {authors or 'tidak ada'})"
        )
        text = text.replace(MIT_TEMPLATE_LINE, holder)
    elif copyright_text:
        text = f"{copyright_text}\n\n{text}"
    return (f"{license_id} (teks standar SPDX; paket tidak membawa berkas lisensi)", text)


def nuget_components(assets: Path, rid: str, nuget_root: Path) -> list[Component]:
    data = json.loads(assets.read_text(encoding="utf-8"))
    target = next((k for k in data["targets"] if k.endswith(f"/{rid}")), None)
    if target is None:
        raise SystemExit(f"target untuk RID {rid} tidak ada di {assets}; jalankan restore/publish dengan -r {rid}")
    out: list[Component] = []
    for key, info in sorted(data["targets"][target].items()):
        if info.get("type") != "package":
            continue
        name, version = key.split("/", 1)
        pkg_dir = nuget_root / name.lower() / version.lower()
        lic, url, texts = "TIDAK DITEMUKAN", "", []
        copyright_text = authors = ""
        nuspec = next(pkg_dir.glob("*.nuspec"), None)
        if nuspec is not None:
            meta = ET.parse(nuspec).getroot().find("{*}metadata")
            if meta is not None:
                el = meta.find("{*}license")
                if el is not None and el.get("type") == "expression":
                    lic = (el.text or "").strip()
                elif el is not None and el.get("type") == "file" and (pkg_dir / (el.text or "")).is_file():
                    lic = "Lihat berkas lisensi"
                    texts.append((el.text or "", read_text(pkg_dir / (el.text or ""))))
                lu = meta.find("{*}licenseUrl")
                if lu is not None and lic == "TIDAK DITEMUKAN":
                    lic = f"Lihat {lu.text}"
                pu = meta.find("{*}projectUrl")
                url = (pu.text or "").strip() if pu is not None else ""
                copyright_el, authors_el = meta.find("{*}copyright"), meta.find("{*}authors")
                copyright_text = (copyright_el.text or "").strip() if copyright_el is not None else ""
                authors = (authors_el.text or "").strip() if authors_el is not None else ""
        for f in sorted(pkg_dir.iterdir()) if pkg_dir.is_dir() else []:
            if f.is_file() and LICENSE_NAMES.match(f.name) and all(f.name != t[0] for t in texts):
                texts.append((f.name, read_text(f)))
        if not texts and (standard := standard_text(lic, copyright_text, authors)):
            texts.append(standard)
        out.append(Component("nuget", name, version, lic, texts, url))
    return out


def dotnet_runtime(nuget_root: Path, rid: str) -> list[Component]:
    out = []
    for pack in sorted((nuget_root / f"microsoft.netcore.app.runtime.{rid}").glob("*")):
        texts = [(f.name, read_text(f)) for f in sorted(pack.iterdir()) if f.is_file() and LICENSE_NAMES.match(f.name)]
        out.append(Component("runtime", f"Microsoft.NETCore.App.Runtime.{rid}", pack.name, "MIT", texts,
                             "https://github.com/dotnet/runtime"))
    return out


def python_components(runtime: Path) -> list[Component]:
    out: list[Component] = []
    cpython = next(iter(sorted(runtime.glob("LICENSE.txt")) + sorted(runtime.glob("lib/python3*/LICENSE.txt"))), None)
    version_file = next(iter(runtime.glob("lib/python3*/")), None)
    out.append(Component("runtime", "CPython", version_file.name.removeprefix("python") if version_file else "3",
                         "PSF-2.0", [("LICENSE.txt", read_text(cpython))] if cpython else [], "https://www.python.org"))
    for info in sorted(runtime.glob("**/site-packages/*.dist-info")):
        if info.name.startswith("cybernalar_engine-"):
            continue  # komponen CyberNalar sendiri (Apache-2.0, LICENSE di akar paket)
        meta = email.parser.Parser().parsestr((info / "METADATA").read_text(encoding="utf-8", errors="replace"))
        lic = meta.get("License-Expression") or ""
        if not lic:
            classifiers = [c.split("::")[-1].strip() for c in meta.get_all("Classifier") or [] if c.startswith("License ::")]
            lic = "; ".join(classifiers) or (meta.get("License") or "").splitlines()[0] if (classifiers or meta.get("License")) else ""
        files = sorted(p for p in info.rglob("*") if p.is_file() and LICENSE_NAMES.match(p.name))
        out.append(Component("pypi", meta["Name"], meta["Version"], lic or "TIDAK DITEMUKAN",
                             [(f.relative_to(info).as_posix(), read_text(f)) for f in files], meta.get("Home-page") or ""))
    return out


def font_components() -> list[Component]:
    fonts = ROOT / "src" / "CyberNalar.Desktop" / "Assets" / "Fonts"
    return [Component("font", f.stem.removeprefix("OFL-"), "-", "OFL-1.1", [(f.name, read_text(f))])
            for f in sorted(fonts.glob("OFL-*.txt"))]


def write_notices(components: list[Component], product: str, path: Path) -> None:
    lines = [f"{product} — Pemberitahuan pihak ketiga / Third-party notices", "",
             "CyberNalar dilisensikan Apache-2.0 (lihat LICENSE). Paket ini juga memuat komponen berikut,",
             "masing-masing di bawah lisensinya sendiri.", ""]
    for c in components:
        lines.append(f"- [{c.kind}] {c.name} {c.version} — {c.license}" + (f" — {c.url}" if c.url else ""))
    for c in components:
        for fname, text in c.texts:
            lines += ["", "=" * 78, f"{c.name} {c.version} — {fname}", "=" * 78, text]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def write_sbom(components: list[Component], product: str, version: str, path: Path) -> None:
    def lic(c: Component) -> list[dict[str, object]]:
        if c.license and " " not in c.license and c.license != "TIDAK DITEMUKAN":
            return [{"expression": c.license}]
        return [{"license": {"name": c.license}}]

    doc = {
        "bomFormat": "CycloneDX", "specVersion": "1.6", "version": 1,
        "metadata": {"component": {"type": "application", "name": product, "version": version,
                                   "licenses": [{"expression": "Apache-2.0"}]}},
        "components": [
            {"type": "library", "name": c.name, "version": c.version, "licenses": lic(c),
             **({"purl": c.purl} if c.purl else {})}
            for c in components
        ],
    }
    path.write_text(json.dumps(doc, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--assets", type=Path, required=True, help="obj/project.assets.json aplikasi desktop")
    p.add_argument("--rid", required=True)
    p.add_argument("--nuget-root", type=Path, default=Path.home() / ".nuget" / "packages")
    p.add_argument("--python-runtime", type=Path, required=True)
    p.add_argument("--product", default="CyberNalar")
    p.add_argument("--version", required=True)
    p.add_argument("--notices", type=Path, required=True)
    p.add_argument("--sbom", type=Path, required=True)
    a = p.parse_args(argv)
    comps = (nuget_components(a.assets, a.rid, a.nuget_root) + dotnet_runtime(a.nuget_root, a.rid)
             + python_components(a.python_runtime) + font_components())
    write_notices(comps, f"{a.product} {a.version}", a.notices)
    write_sbom(comps, a.product, a.version, a.sbom)
    missing = [f"{c.kind}:{c.name} {c.version}" for c in comps if c.license == "TIDAK DITEMUKAN"]
    no_text = [f"{c.kind}:{c.name} {c.version}" for c in comps if not c.texts]
    print(f"{len(comps)} komponen; tanpa lisensi: {len(missing)}; tanpa teks lisensi: {len(no_text)}")
    for m in missing:
        print(f"  lisensi tidak ditemukan: {m}")
    for m in no_text:
        print(f"  hanya ID lisensi, tanpa teks: {m}")
    # Checklist rilis butir 13: setiap komponen harus membawa teks lisensi lengkap.
    return 2 if missing or no_text else 0


if __name__ == "__main__":
    sys.exit(main())
