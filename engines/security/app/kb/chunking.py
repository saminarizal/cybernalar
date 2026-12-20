"""Pemotongan dokumen sadar judul: potongan tidak melintasi bagan judul dan membawa jalur judulnya."""

from __future__ import annotations

import hashlib
import re
from dataclasses import asdict, dataclass, field
from typing import Any

from app.kb.sources import Document, cwe_refs

_HEADING = re.compile(r"^(#{1,4})\s+(.+?)\s*#*$")


@dataclass(slots=True)
class Chunk:
    chunk_id: str
    doc_id: str
    source_id: str
    version: str
    title: str
    section: str
    uri: str
    text: str
    cwe_ids: list[int] = field(default_factory=list)
    license: str = ""

    def as_dict(self) -> dict[str, Any]:
        return asdict(self)


def _sections(text: str) -> list[tuple[str, str]]:
    path: list[str] = []
    out: list[tuple[str, list[str]]] = [("", [])]
    in_code = False
    for line in text.splitlines():
        if line.strip().startswith("```"):
            in_code = not in_code
        m = None if in_code else _HEADING.match(line)
        if m:
            level = len(m.group(1))
            path = [*path[: level - 1], m.group(2).strip()]
            out.append((" > ".join(path), []))
        else:
            out[-1][1].append(line)
    return [(sec, "\n".join(lines).strip()) for sec, lines in out if "\n".join(lines).strip()]


def _pack(paragraphs: list[str], max_chars: int) -> list[str]:
    chunks: list[str] = []
    cur = ""
    for para in paragraphs:
        while len(para) > max_chars:  # paragraf sangat panjang dipotong pada batas kalimat terdekat
            cut = para.rfind(". ", 0, max_chars)
            cut = cut + 1 if cut > max_chars // 2 else max_chars
            if cur:
                chunks.append(cur)
                cur = ""
            chunks.append(para[:cut].strip())
            para = para[cut:].strip()
        if cur and len(cur) + len(para) + 2 > max_chars:
            chunks.append(cur)
            cur = para
        else:
            cur = f"{cur}\n\n{para}" if cur else para
    if cur:
        chunks.append(cur)
    return [c for c in chunks if c.strip()]


def chunk_document(doc: Document, version: str, license_name: str, max_chars: int = 1600) -> list[Chunk]:
    chunks = []
    for section, body in _sections(doc.text):
        paragraphs = [p.strip() for p in re.split(r"\n\s*\n", body) if p.strip()]
        for i, piece in enumerate(_pack(paragraphs, max_chars)):
            digest = hashlib.sha256(f"{doc.doc_id}|{section}|{i}|{piece}".encode()).hexdigest()[:16]
            chunks.append(
                Chunk(
                    chunk_id=f"{doc.source_id}@{version}#{digest}",
                    doc_id=doc.doc_id,
                    source_id=doc.source_id,
                    version=version,
                    title=doc.title,
                    section=section,
                    uri=doc.uri,
                    text=piece,
                    cwe_ids=sorted(set(doc.cwe_ids) | set(cwe_refs(piece)))
                    if doc.source_id != "mitre-cwe"
                    else list(doc.cwe_ids),
                    license=license_name,
                )
            )
    return chunks
