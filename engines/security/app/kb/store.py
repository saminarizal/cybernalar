"""Penyimpanan basis pengetahuan di workspace: katalog sumber berversi, snapshot potongan, dan indeks turunan.

Tata letak:
    kb/catalog.json                         katalog sumber, versi, status (active/superseded), indeks
    kb/sources/<source>/<version>/chunks.jsonl
    kb/index/vectors.npy, kb/index/ids.json  vektor rapat untuk potongan versi aktif (opsional)

Engine adalah satu-satunya penulis folder ini. Pembaruan sumber membuat versi baru; versi lama ditandai
`superseded` dan tetap ada sampai dipangkas sehingga analisis lama tetap dapat ditelusuri ke rujukannya.
"""

from __future__ import annotations

import hashlib
import json
import os
import threading
from collections.abc import Callable, Iterator
from dataclasses import asdict, dataclass
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

import numpy as np

from app.kb.chunking import Chunk, chunk_document
from app.kb.index import BM25, DenseIndex, Embedder, embed_prefixes, rrf, top_k
from app.kb.sources import Document, SourceMeta

CATALOG_FORMAT = 1


def _now() -> str:
    return datetime.now(UTC).replace(microsecond=0).isoformat().replace("+00:00", "Z")


def _atomic_write(path: Path, data: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_bytes(data)
    os.replace(tmp, path)


@dataclass(slots=True)
class Hit:
    rank: int
    score: float
    chunk: dict[str, Any]
    signals: dict[str, float]


class KnowledgeBase:
    def __init__(self, root: Path) -> None:
        self.root = root
        self._lock = threading.RLock()
        self._cache: tuple[str, list[dict[str, Any]], BM25, DenseIndex | None, str | None] | None = None

    # -------------------------------------------------------------- katalog

    @property
    def catalog_path(self) -> Path:
        return self.root / "catalog.json"

    def catalog(self) -> dict[str, Any]:
        if self.catalog_path.exists():
            data: dict[str, Any] = json.loads(self.catalog_path.read_text("utf-8"))
            return data
        return {"format": CATALOG_FORMAT, "sources": {}, "index": None}

    def _save(self, cat: dict[str, Any]) -> None:
        _atomic_write(self.catalog_path, json.dumps(cat, ensure_ascii=False, indent=1).encode())
        self._cache = None

    def active_versions(self) -> dict[str, str]:
        out = {}
        for sid, entry in self.catalog()["sources"].items():
            for v in entry["versions"]:
                if v["status"] == "active":
                    out[sid] = v["version"]
        return out

    def snapshot_id(self) -> str:
        """Identitas gabungan versi aktif; disimpan bersama setiap analisis untuk ketertelusuran."""
        av = self.active_versions()
        return hashlib.sha256(json.dumps(av, sort_keys=True).encode()).hexdigest()[:16] if av else "empty"

    # -------------------------------------------------------------- ingest

    def add_snapshot(
        self, meta: SourceMeta, version: str, docs: list[Document], max_chars: int = 1600
    ) -> dict[str, Any]:
        if not docs:
            raise ValueError("A snapshot without documents is rejected.")
        safe_version = "".join(c if c.isalnum() or c in "._-" else "_" for c in version)[:80]
        chunks = [c for d in docs for c in chunk_document(d, safe_version, meta.license, max_chars)]
        body = "\n".join(json.dumps(c.as_dict(), ensure_ascii=False) for c in chunks).encode()
        # Hash isi tidak memuat label versi agar sumber yang tidak berubah dikenali walau label versinya baru.
        content_sha = hashlib.sha256(
            "\n".join(
                f"{d.doc_id}|{d.title}|{d.uri}|{d.text}" for d in sorted(docs, key=lambda d: d.doc_id)
            ).encode()
        ).hexdigest()
        with self._lock:
            cat = self.catalog()
            entry = cat["sources"].setdefault(meta.source_id, {"meta": asdict(meta), "versions": []})
            entry["meta"] = asdict(meta)
            previous = next((v for v in entry["versions"] if v["status"] == "active"), None)
            if previous and previous["content_sha256"] == content_sha:
                return {
                    "source_id": meta.source_id,
                    "version": previous["version"],
                    "unchanged": True,
                    "doc_count": previous["doc_count"],
                    "chunk_count": previous["chunk_count"],
                }
            diff = self._diff(meta.source_id, previous, docs)
            _atomic_write(self.root / "sources" / meta.source_id / safe_version / "chunks.jsonl", body)
            doc_hashes = {d.doc_id: hashlib.sha256(d.text.encode()).hexdigest()[:16] for d in docs}
            _atomic_write(
                self.root / "sources" / meta.source_id / safe_version / "docs.json",
                json.dumps(doc_hashes, sort_keys=True).encode(),
            )
            for v in entry["versions"]:
                if v["status"] == "active":
                    v["status"] = "superseded"
                    v["superseded_at"] = _now()
            entry["versions"] = [v for v in entry["versions"] if v["version"] != safe_version]
            entry["versions"].append(
                {
                    "version": safe_version,
                    "ingested_at": _now(),
                    "content_sha256": content_sha,
                    "doc_count": len(docs),
                    "chunk_count": len(chunks),
                    "status": "active",
                }
            )
            cat["index"] = None  # indeks lama tidak lagi cocok dengan versi aktif
            self._save(cat)
        return {
            "source_id": meta.source_id,
            "version": safe_version,
            "unchanged": False,
            "doc_count": len(docs),
            "chunk_count": len(chunks),
            "diff": diff,
        }

    def _diff(self, sid: str, previous: dict[str, Any] | None, docs: list[Document]) -> dict[str, int]:
        new = {d.doc_id: hashlib.sha256(d.text.encode()).hexdigest()[:16] for d in docs}
        if previous is None:
            return {"added": len(new), "removed": 0, "changed": 0}
        path = self.root / "sources" / sid / previous["version"] / "docs.json"
        old: dict[str, str] = json.loads(path.read_text("utf-8")) if path.exists() else {}
        return {
            "added": len(new.keys() - old.keys()),
            "removed": len(old.keys() - new.keys()),
            "changed": sum(1 for k in new.keys() & old.keys() if new[k] != old[k]),
        }

    def prune(self, keep_superseded: int = 0) -> int:
        """Hapus versi superseded selain `keep_superseded` terbaru per sumber. Mengembalikan jumlah
        dihapus."""
        removed = 0
        with self._lock:
            cat = self.catalog()
            for sid, entry in cat["sources"].items():
                old = [v for v in entry["versions"] if v["status"] == "superseded"]
                for v in old[: max(0, len(old) - keep_superseded)]:
                    folder = self.root / "sources" / sid / v["version"]
                    for f in folder.glob("*"):
                        f.unlink()
                    if folder.exists():
                        folder.rmdir()
                    entry["versions"].remove(v)
                    removed += 1
            self._save(cat)
        return removed

    # -------------------------------------------------------------- indeks

    def iter_active_chunks(self) -> Iterator[dict[str, Any]]:
        for sid, version in sorted(self.active_versions().items()):
            path = self.root / "sources" / sid / version / "chunks.jsonl"
            with path.open("r", encoding="utf-8") as fh:
                for line in fh:
                    if line.strip():
                        yield json.loads(line)

    def build_index(
        self,
        embedder: Embedder | None,
        embed_model: str | None,
        batch: int = 32,
        progress: Callable[[int, int], None] | None = None,
        cancelled: Callable[[], bool] | None = None,
    ) -> dict[str, Any]:
        chunks = list(self.iter_active_chunks())
        info: dict[str, Any] = {
            "built_at": _now(),
            "snapshot_id": self.snapshot_id(),
            "chunk_count": len(chunks),
            "embed_model": None,
            "dims": None,
            "modes": ["bm25"],
        }
        if embedder is not None and chunks:
            _, doc_prefix = embed_prefixes(embed_model)
            vectors: list[list[float]] = []
            for start in range(0, len(chunks), batch):
                if cancelled and cancelled():
                    raise InterruptedError
                texts = [
                    f"{doc_prefix}{c['title']}\n{c['section']}\n{c['text']}"[:6000]
                    for c in chunks[start : start + batch]
                ]
                vectors.extend(embedder(texts))
                if progress:
                    progress(min(start + batch, len(chunks)), len(chunks))
            arr = np.asarray(vectors, dtype=np.float32)
            _atomic_write(
                self.root / "index" / "ids.json", json.dumps([c["chunk_id"] for c in chunks]).encode()
            )
            buf = self.root / "index" / "vectors.npy"
            buf.parent.mkdir(parents=True, exist_ok=True)
            np.save(buf.with_suffix(".tmp.npy"), arr)
            os.replace(buf.with_suffix(".tmp.npy"), buf)
            info.update(
                {"embed_model": embed_model, "dims": int(arr.shape[1]), "modes": ["bm25", "dense", "hybrid"]}
            )
        with self._lock:
            cat = self.catalog()
            cat["index"] = info
            self._save(cat)
        return info

    def _load(self) -> tuple[list[dict[str, Any]], BM25, DenseIndex | None, str | None]:
        key = self.snapshot_id()
        if self._cache and self._cache[0] == key:
            return self._cache[1], self._cache[2], self._cache[3], self._cache[4]
        chunks = list(self.iter_active_chunks())
        bm25 = BM25([f"{c['title']} {c['section']} {c['text']}" for c in chunks])
        dense, model = None, None
        info = self.catalog().get("index")
        ids_path = self.root / "index" / "ids.json"
        if info and info.get("embed_model") and info.get("snapshot_id") == key and ids_path.exists():
            ids = json.loads(ids_path.read_text("utf-8"))
            if ids == [c["chunk_id"] for c in chunks]:
                dense = DenseIndex(np.load(self.root / "index" / "vectors.npy"))
                model = info["embed_model"]
        self._cache = (key, chunks, bm25, dense, model)
        return chunks, bm25, dense, model

    def search(
        self,
        query: str,
        k: int = 5,
        mode: str = "hybrid",
        sources: list[str] | None = None,
        query_embedder: Embedder | None = None,
    ) -> list[Hit]:
        chunks, bm25, dense, model = self._load()
        if not chunks:
            return []
        allowed = None
        if sources:
            allowed = np.array([c["source_id"] in sources for c in chunks])
        pool = max(k * 10, 50)
        lex = [(i, s) for i, s in top_k(bm25.scores(query), pool, allowed) if s > 0]
        sem: list[tuple[int, float]] = []
        if mode in ("dense", "hybrid"):
            if dense is None or query_embedder is None:
                if mode == "dense":
                    raise LookupError(
                        "The vector index has not been built or the embedding model is unavailable."
                    )
            else:
                q_prefix, _ = embed_prefixes(model)
                sem = top_k(dense.scores(query_embedder([q_prefix + query])[0]), pool, allowed)
        if mode == "bm25" or not sem:
            ranked = lex[:k]
            signals = {i: {"bm25": s} for i, s in lex}
        elif mode == "dense":
            ranked = sem[:k]
            signals = {i: {"dense": s} for i, s in sem}
        else:
            ranked = rrf([[i for i, _ in lex], [i for i, _ in sem]])[:k]
            signals = {}
            for i, s in lex:
                signals.setdefault(i, {})["bm25"] = s
            for i, s in sem:
                signals.setdefault(i, {})["dense"] = s
        return [
            Hit(
                rank=r,
                score=round(score, 6),
                chunk=chunks[i],
                signals={k2: round(v, 4) for k2, v in signals.get(i, {}).items()},
            )
            for r, (i, score) in enumerate(ranked, start=1)
        ]

    def known_cwes(self) -> set[int] | None:
        if "mitre-cwe" not in self.active_versions():
            return None
        chunks, _, _, _ = self._load()
        return {c["cwe_ids"][0] for c in chunks if c["source_id"] == "mitre-cwe" and c["cwe_ids"]}

    def chunk_by_id(self, chunk_id: str) -> Chunk | None:
        for c in self._load()[0]:
            if c["chunk_id"] == chunk_id:
                return Chunk(**c)
        return None
