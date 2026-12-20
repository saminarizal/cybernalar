"""Basis pengetahuan: pengurai sumber, pemotongan, versi snapshot, indeks BM25/vektor/hibrida."""

from __future__ import annotations

import io
import json
import zipfile
from pathlib import Path

import pytest
from defusedxml import EntitiesForbidden

from app.kb.chunking import chunk_document
from app.kb.ingest import IngestError, from_local
from app.kb.sources import SOURCES, Document, parse_cve_json5, parse_cwe_xml, parse_osv
from app.kb.store import KnowledgeBase
from tests.ai_fakes import embedder

# Struktur mengikuti skema CWE 7.x; teksnya contoh uji, bukan isi katalog MITRE.
CWE_XML = b"""<?xml version="1.0" encoding="UTF-8"?>
<Weakness_Catalog xmlns="http://cwe.mitre.org/cwe-7" Name="CWE" Version="9.99" Date="2026-01-01">
 <Weaknesses>
  <Weakness ID="89" Name="Contoh SQL" Abstraction="Base" Structure="Simple" Status="Stable">
   <Description>Teks uji tentang query SQL dari input.</Description>
   <Common_Consequences><Consequence><Scope>Confidentiality</Scope><Impact>Read Application Data</Impact></Consequence></Common_Consequences>
   <Potential_Mitigations><Mitigation><Phase>Implementation</Phase><Description><xhtml:p xmlns:xhtml="http://www.w3.org/1999/xhtml">Gunakan parameter.</xhtml:p></Description></Mitigation></Potential_Mitigations>
   <Related_Weaknesses><Related_Weakness Nature="ChildOf" CWE_ID="943"/></Related_Weaknesses>
  </Weakness>
  <Weakness ID="1" Name="Usang" Abstraction="Base" Status="Deprecated"><Description>x</Description></Weakness>
 </Weaknesses>
</Weakness_Catalog>"""


def test_cwe_xml_parser_and_zip() -> None:
    version, docs = parse_cwe_xml(CWE_XML)
    assert version == "9.99" and [d.doc_id for d in docs] == ["CWE-89"]
    d = docs[0]
    assert "Mitigation (Implementation): Gunakan parameter." in d.text and d.metadata["related_cwes"] == [943]
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as zf:
        zf.writestr("cwec_v9.99.xml", CWE_XML)
    assert parse_cwe_xml(buf.getvalue())[1][0].doc_id == "CWE-89"


def test_cwe_parser_rejects_entity_expansion() -> None:
    bomb = b'<?xml version="1.0"?><!DOCTYPE x [<!ENTITY a "aaaa"><!ENTITY b "&a;&a;">]><Weakness_Catalog>&b;</Weakness_Catalog>'
    with pytest.raises(EntitiesForbidden):
        parse_cwe_xml(bomb)


def test_cve_and_osv_parsers() -> None:
    cve = {
        "cveMetadata": {"cveId": "CVE-2099-0001", "dateUpdated": "2099-01-01"},
        "containers": {
            "cna": {
                "title": "Uji",
                "descriptions": [{"lang": "en", "value": "Deskripsi uji."}],
                "problemTypes": [{"descriptions": [{"cweId": "CWE-502", "description": "x"}]}],
                "metrics": [{"cvssV3_1": {"baseScore": 9.8, "vectorString": "CVSS:3.1/AV:N"}}],
                "affected": [{"vendor": "v", "product": "p"}],
                "references": [{"url": "https://e.test"}],
            }
        },
    }
    d = parse_cve_json5(json.dumps(cve).encode())
    assert (
        d.cwe_ids == [502] and d.metadata["cvss"]["baseScore"] == 9.8 and "CNA CVSS cvssV3_1: 9.8" in d.text
    )
    osv = {
        "id": "GHSA-aaaa-bbbb-cccc",
        "summary": "Uji",
        "details": "Detail",
        "aliases": ["CVE-2099-0001"],
        "database_specific": {"cwe_ids": ["CWE-79"]},
        "affected": [{"package": {"ecosystem": "PyPI", "name": "x"}}],
    }
    o = parse_osv(json.dumps(osv).encode())
    assert o.cwe_ids == [79] and o.uri == "https://github.com/advisories/GHSA-aaaa-bbbb-cccc"


def test_chunking_keeps_heading_path_and_size() -> None:
    para = "Kalimat uji yang cukup panjang. " * 80
    doc = Document(
        "d",
        "owasp-cheatsheets",
        "Judul",
        "u",
        f"# A\n\nIntro\n\n## B\n\n{para}\n\n```\n# bukan judul\n```",
        [],
    )
    chunks = chunk_document(doc, "v1", "CC BY-SA 4.0", max_chars=800)
    assert chunks[0].section == "A" and all(c.section.startswith("A > B") for c in chunks[1:])
    assert max(len(c.text) for c in chunks) <= 800
    assert all(c.license == "CC BY-SA 4.0" and c.chunk_id.startswith("owasp-cheatsheets@v1#") for c in chunks)


def _docs(n: int, extra: str = "") -> list[Document]:
    topics = [
        "SQL query injection parameter",
        "shell command subprocess",
        "pickle deserialization",
        "random token",
    ]
    return [
        Document(
            f"t:{i}",
            "owasp-cheatsheets",
            f"Doc {i}",
            f"https://e.test/{i}",
            f"# Doc {i}\n\n{topics[i % 4]} {extra}",
        )
        for i in range(n)
    ]


def test_snapshot_versioning_diff_prune(tmp_path: Path) -> None:
    kb = KnowledgeBase(tmp_path / "kb")
    first = kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v1", _docs(4))
    assert first["diff"] == {"added": 4, "removed": 0, "changed": 0}
    snap1 = kb.snapshot_id()
    assert kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v1b", _docs(4))["unchanged"] is True
    docs = _docs(3, "diubah")
    second = kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v2", docs)
    assert second["diff"] == {"added": 0, "removed": 1, "changed": 3}
    versions = kb.catalog()["sources"]["owasp-cheatsheets"]["versions"]
    assert [(v["version"], v["status"]) for v in versions] == [("v1", "superseded"), ("v2", "active")]
    assert kb.snapshot_id() != snap1 and kb.catalog()["index"] is None
    assert kb.prune() == 1 and not (tmp_path / "kb/sources/owasp-cheatsheets/v1").exists()
    with pytest.raises(ValueError):
        kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v3", [])


def test_bm25_dense_hybrid_search(tmp_path: Path) -> None:
    kb = KnowledgeBase(tmp_path / "kb")
    kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v1", _docs(8))
    info = kb.build_index(embedder, "uji-embed")
    assert info["modes"] == ["bm25", "dense", "hybrid"] and info["dims"] == 21
    lex = kb.search("subprocess shell command", k=2, mode="bm25")
    assert all("shell" in h.chunk["text"] for h in lex) and lex[0].signals["bm25"] > 0
    dense = kb.search("pickle", k=2, mode="dense", query_embedder=embedder)
    assert "pickle" in dense[0].chunk["text"]
    hyb = kb.search("sql query", k=3, mode="hybrid", query_embedder=embedder)
    assert "SQL" in hyb[0].chunk["text"] and set(hyb[0].signals) == {"bm25", "dense"}
    # Indeks basi setelah versi berubah: mode dense ditolak, hibrida turun ke BM25.
    kb.add_snapshot(SOURCES["owasp-cheatsheets"], "v2", _docs(8, "baru"))
    with pytest.raises(LookupError):
        kb.search("pickle", mode="dense", query_embedder=embedder)
    assert kb.search("pickle", mode="hybrid", query_embedder=embedder)[0].signals.keys() == {"bm25"}
    assert kb.search("pickle", sources=["mitre-cwe"]) == []


def test_ingest_from_local_repo_zip_and_user_document(tmp_path: Path) -> None:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as zf:
        zf.writestr("CheatSheetSeries-abc/cheatsheets/Uji_Cheat_Sheet.md", "# Uji Cheat Sheet\n\nIsi CWE-89.")
        zf.writestr("CheatSheetSeries-abc/README.md", "# bukan")
        zf.writestr("CheatSheetSeries-abc/../evil.md", "# jalur")
    path = tmp_path / "cs.zip"
    path.write_bytes(buf.getvalue())
    meta, version, docs = from_local("owasp-cheatsheets", path)
    assert [d.doc_id for d in docs] == ["owasp-cheatsheets:Uji_Cheat_Sheet"] and docs[0].cwe_ids == [89]
    assert docs[
        0
    ].uri == "https://cheatsheetseries.owasp.org/cheatsheets/Uji_Cheat_Sheet.html" and version.startswith(
        "sha256-"
    )
    note = tmp_path / "paper.md"
    note.write_text("# Makalah\n\nIsi.")
    with pytest.raises(IngestError):
        from_local("user-document", note, user_meta={"title": "Makalah"})
    meta, _, docs = from_local(
        "user-document", note, user_meta={"title": "Makalah Uji", "license": "CC BY 4.0"}
    )
    assert meta.source_id == "user-makalah-uji" and meta.license == "CC BY 4.0" and docs
    with pytest.raises(IngestError):
        from_local("tidak-ada", note)
