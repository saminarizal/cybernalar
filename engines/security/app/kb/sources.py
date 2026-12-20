"""Daftar sumber resmi yang boleh masuk basis pengetahuan, beserta lisensi dan pengurai masing-masing.

Lisensi diverifikasi 2026-12-20 (docs/10 §5, docs/15 §5). Sumber di luar daftar ini hanya dapat ditambahkan sebagai
dokumen pengguna dengan lisensi yang dinyatakan eksplisit oleh pengguna (`user-document`).
"""

from __future__ import annotations

import io
import json
import re
import zipfile
from collections.abc import Iterable
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

from defusedxml import ElementTree as SafeET

MAX_DOC_CHARS = 400_000


@dataclass(frozen=True, slots=True)
class SourceMeta:
    source_id: str
    title: str
    publisher: str
    license: str
    license_url: str
    homepage: str
    kind: str  # weakness_catalog | guidance | vulnerability_record | advisory | standard | user


SOURCES: dict[str, SourceMeta] = {
    "mitre-cwe": SourceMeta(
        "mitre-cwe",
        "Common Weakness Enumeration (CWE)",
        "The MITRE Corporation",
        "CWE Terms of Use (salinan wajib memuat penanda hak cipta MITRE)",
        "https://cwe.mitre.org/about/termsofuse.html",
        "https://cwe.mitre.org/",
        "weakness_catalog",
    ),
    "owasp-cheatsheets": SourceMeta(
        "owasp-cheatsheets",
        "OWASP Cheat Sheet Series",
        "OWASP Foundation",
        "CC BY-SA 4.0",
        "https://creativecommons.org/licenses/by-sa/4.0/",
        "https://cheatsheetseries.owasp.org/",
        "guidance",
    ),
    "owasp-top10-2025": SourceMeta(
        "owasp-top10-2025",
        "OWASP Top 10:2025",
        "OWASP Foundation",
        "CC BY-SA 4.0",
        "https://creativecommons.org/licenses/by-sa/4.0/",
        "https://owasp.org/Top10/2025/",
        "guidance",
    ),
    "nist-sp-800-218": SourceMeta(
        "nist-sp-800-218",
        "NIST SP 800-218 Secure Software Development Framework (SSDF) 1.1",
        "National Institute of Standards and Technology",
        "Karya pegawai NIST, tidak dilindungi hak cipta di AS (17 U.S.C. §105); dapat dilindungi di "
        "negara lain",
        "https://www.nist.gov/open/copyright-fair-use-and-licensing-statements-srd-data-software-and-technical-series-publications",
        "https://doi.org/10.6028/NIST.SP.800-218",
        "standard",
    ),
    "cve": SourceMeta(
        "cve",
        "CVE Records (CVE JSON 5)",
        "CVE Program",
        "CVE Terms of Use",
        "https://www.cve.org/Legal/TermsOfUse",
        "https://github.com/CVEProject/cvelistV5",
        "vulnerability_record",
    ),
    "github-advisories": SourceMeta(
        "github-advisories",
        "GitHub Advisory Database (format OSV)",
        "GitHub",
        "CC BY 4.0",
        "https://github.com/github/advisory-database/blob/main/LICENSE.md",
        "https://github.com/advisories",
        "advisory",
    ),
}


@dataclass(slots=True)
class Document:
    doc_id: str
    source_id: str
    title: str
    uri: str
    text: str
    cwe_ids: list[int] = field(default_factory=list)
    metadata: dict[str, Any] = field(default_factory=dict)


_CWE_REF = re.compile(r"\bCWE-(\d{1,5})\b")


def cwe_refs(text: str) -> list[int]:
    return sorted({int(m) for m in _CWE_REF.findall(text)})


# ------------------------------------------------------------------ CWE XML


def _text(el: Any) -> str:
    """Teks rapi dari elemen CWE (deskripsi dapat berisi XHTML bersarang)."""
    if el is None:
        return ""
    return re.sub(r"\s+", " ", " ".join(t.strip() for t in el.itertext() if t.strip())).strip()


def parse_cwe_xml(data: bytes) -> tuple[str, list[Document]]:
    """Mengembalikan (versi katalog, dokumen per weakness). Weakness berstatus Deprecated dilewati."""
    if data[:2] == b"PK":
        with zipfile.ZipFile(io.BytesIO(data)) as zf:
            name = next(n for n in zf.namelist() if n.endswith(".xml"))
            data = zf.read(name)
    root = SafeET.fromstring(data)
    ns = root.tag.split("}")[0] + "}" if root.tag.startswith("{") else ""
    version = root.get("Version") or "unknown"
    docs = []
    for w in root.iter(f"{ns}Weakness"):
        if w.get("Status") == "Deprecated":
            continue
        wid = int(w.get("ID", "0"))
        name = w.get("Name", "")
        parts = [
            f"CWE-{wid}: {name}",
            f"Abstraction: {w.get('Abstraction', '')}. Status: {w.get('Status', '')}.",
        ]
        parts.append("Description: " + _text(w.find(f"{ns}Description")))
        ext = _text(w.find(f"{ns}Extended_Description"))
        if ext:
            parts.append("Extended description: " + ext)
        for cons in w.iterfind(f"{ns}Common_Consequences/{ns}Consequence"):
            scopes = ", ".join(_text(s) for s in cons.iterfind(f"{ns}Scope"))
            impacts = ", ".join(_text(s) for s in cons.iterfind(f"{ns}Impact"))
            parts.append(
                f"Consequence: scope {scopes}; impact {impacts}. {_text(cons.find(f'{ns}Note'))}".strip()
            )
        for mit in w.iterfind(f"{ns}Potential_Mitigations/{ns}Mitigation"):
            phase = ", ".join(_text(p) for p in mit.iterfind(f"{ns}Phase"))
            parts.append(f"Mitigation ({phase}): {_text(mit.find(f'{ns}Description'))}")
        for det in w.iterfind(f"{ns}Detection_Methods/{ns}Detection_Method"):
            parts.append(
                f"Detection ({_text(det.find(f'{ns}Method'))}): {_text(det.find(f'{ns}Description'))}"
            )
        related = [
            int(r.get("CWE_ID", "0"))
            for r in w.iterfind(f"{ns}Related_Weaknesses/{ns}Related_Weakness")
            if r.get("Nature") in {"ChildOf", "ParentOf", "CanPrecede", "PeerOf"}
        ]
        docs.append(
            Document(
                doc_id=f"CWE-{wid}",
                source_id="mitre-cwe",
                title=f"CWE-{wid}: {name}",
                uri=f"https://cwe.mitre.org/data/definitions/{wid}.html",
                text="\n\n".join(p for p in parts if p),
                cwe_ids=[wid],
                metadata={"abstraction": w.get("Abstraction"), "related_cwes": sorted(set(related))},
            )
        )
    return version, docs


# ------------------------------------------------------------------ Markdown (OWASP)


def parse_markdown_files(files: Iterable[tuple[str, str]], source_id: str, uri_for: Any) -> list[Document]:
    """`files` = (path relatif, isi). `uri_for(path)` membentuk URL publik halaman tersebut."""
    docs = []
    for rel, body in files:
        body = body[:MAX_DOC_CHARS]
        m = re.search(r"^#\s+(.+)$", body, re.M)
        title = (m.group(1) if m else Path(rel).stem.replace("_", " ")).strip()
        title = re.sub(r"!\[[^\]]*\]\([^)]*\)|\{[^}]*\}", "", title).strip() or Path(rel).stem
        docs.append(
            Document(
                doc_id=f"{source_id}:{Path(rel).stem}",
                source_id=source_id,
                title=title,
                uri=uri_for(rel),
                text=body,
                cwe_ids=cwe_refs(body),
                metadata={"path": rel},
            )
        )
    return docs


def cheatsheet_files(root: Path) -> list[tuple[str, str]]:
    return [
        (p.relative_to(root).as_posix(), p.read_text("utf-8", errors="replace"))
        for p in sorted((root / "cheatsheets").glob("*.md"))
    ]


def cheatsheet_uri(rel: str) -> str:
    return f"https://cheatsheetseries.owasp.org/cheatsheets/{Path(rel).stem}.html"


def top10_2025_files(root: Path) -> list[tuple[str, str]]:
    base = root / "2025" / "docs" / "en"
    return [
        (p.relative_to(root).as_posix(), p.read_text("utf-8", errors="replace"))
        for p in sorted(base.glob("A*_2025-*.md"))
    ]


def top10_uri(rel: str) -> str:
    return f"https://owasp.org/Top10/2025/{Path(rel).stem}/"


# ------------------------------------------------------------------ CVE JSON 5 dan OSV


def parse_cve_json5(data: bytes) -> Document:
    rec = json.loads(data)
    cve_id = rec["cveMetadata"]["cveId"]
    cna = rec.get("containers", {}).get("cna", {})
    desc = next(
        (d.get("value", "") for d in cna.get("descriptions", []) if str(d.get("lang", "")).startswith("en")),
        "",
    )
    cwes = sorted(
        {
            int(m)
            for pt in cna.get("problemTypes", [])
            for d in pt.get("descriptions", [])
            for m in _CWE_REF.findall(d.get("cweId", "") + " " + d.get("description", ""))
        }
    )
    cvss: dict[str, Any] = {}
    for metric in cna.get("metrics", []):
        for key in ("cvssV4_0", "cvssV3_1", "cvssV3_0"):
            if key in metric and not cvss:
                cvss = {
                    "version": key,
                    "baseScore": metric[key].get("baseScore"),
                    "vector": metric[key].get("vectorString"),
                }
    affected = [f"{a.get('vendor', '')} {a.get('product', '')}".strip() for a in cna.get("affected", [])][:20]
    refs = [r.get("url") for r in cna.get("references", []) if r.get("url")][:20]
    text = "\n\n".join(
        filter(
            None,
            [
                f"{cve_id}: {cna.get('title', '')}".strip(": "),
                f"Description: {desc}",
                f"Affected: {', '.join(affected)}" if affected else "",
                f"CWE: {', '.join(f'CWE-{c}' for c in cwes)}" if cwes else "",
                f"CNA CVSS {cvss['version']}: {cvss['baseScore']} {cvss['vector']}"
                if cvss
                else "CNA CVSS: not provided",
                "References: " + " ".join(refs) if refs else "",
            ],
        )
    )
    return Document(
        doc_id=cve_id,
        source_id="cve",
        title=cve_id,
        uri=f"https://www.cve.org/CVERecord?id={cve_id}",
        text=text,
        cwe_ids=cwes,
        metadata={"cvss": cvss, "date_updated": rec["cveMetadata"].get("dateUpdated")},
    )


def parse_osv(data: bytes) -> Document:
    rec = json.loads(data)
    vid = rec["id"]
    cwes = sorted(
        {int(m) for c in (rec.get("database_specific") or {}).get("cwe_ids", []) for m in _CWE_REF.findall(c)}
    )
    pkgs = [
        f"{a.get('package', {}).get('ecosystem')}/{a.get('package', {}).get('name')}"
        for a in rec.get("affected", [])
    ][:20]
    text = "\n\n".join(
        filter(
            None,
            [
                f"{vid}: {rec.get('summary', '')}",
                rec.get("details", "")[:20000],
                f"Aliases: {', '.join(rec.get('aliases', []))}" if rec.get("aliases") else "",
                f"Affected packages: {', '.join(pkgs)}" if pkgs else "",
                f"CWE: {', '.join(f'CWE-{c}' for c in cwes)}" if cwes else "",
            ],
        )
    )
    return Document(
        doc_id=vid,
        source_id="github-advisories",
        title=f"{vid}: {rec.get('summary', '')}",
        uri=f"https://github.com/advisories/{vid}"
        if vid.startswith("GHSA-")
        else f"https://osv.dev/vulnerability/{vid}",
        text=text,
        cwe_ids=cwes,
        metadata={"modified": rec.get("modified"), "aliases": rec.get("aliases", [])},
    )


# ------------------------------------------------------------------ PDF (NIST, dokumen pengguna)


def parse_pdf(data: bytes, source_id: str, title: str, uri: str, pages_per_doc: int = 4) -> list[Document]:
    from pypdf import PdfReader

    reader = PdfReader(io.BytesIO(data))
    pages = [(i + 1, re.sub(r"[ \t]+", " ", p.extract_text() or "")) for i, p in enumerate(reader.pages)]
    docs = []
    for start in range(0, len(pages), pages_per_doc):
        group = pages[start : start + pages_per_doc]
        text = "\n\n".join(t for _, t in group if t.strip())
        if not text.strip():
            continue
        first, last = group[0][0], group[-1][0]
        docs.append(
            Document(
                doc_id=f"{source_id}:p{first}-{last}",
                source_id=source_id,
                title=f"{title} (hlm. {first}-{last})",
                uri=f"{uri}#page={first}",
                text=text[:MAX_DOC_CHARS],
                cwe_ids=cwe_refs(text),
                metadata={"pages": [first, last]},
            )
        )
    return docs
