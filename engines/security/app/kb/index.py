"""Indeks retrieval: BM25 (leksikal, selalu tersedia), vektor rapat (bila model embedding ada), dan fusi RRF.

Indeks bersifat turunan (ADR-0020): dapat dihapus dan dibangun ulang dari snapshot sumber. Pencarian vektor
memakai cosine eksak di numpy; ukuran korpus (ribuan potongan) tidak membutuhkan ANN atau server vektor.
"""

from __future__ import annotations

import math
import re
from collections import Counter
from collections.abc import Callable, Sequence

import numpy as np

_TOKEN = re.compile(r"[a-z0-9_]+")
_STOP = frozenset(
    "the a an and or of to in on for is are be by with as at this that it from not can may use".split()
)

Embedder = Callable[[list[str]], list[list[float]]]


def tokenize(text: str) -> list[str]:
    return [t for t in _TOKEN.findall(text.lower()) if t not in _STOP and len(t) > 1]


class BM25:
    def __init__(self, docs: Sequence[str], k1: float = 1.2, b: float = 0.75) -> None:
        self.k1, self.b = k1, b
        self.tfs = [Counter(tokenize(d)) for d in docs]
        self.lengths = [sum(tf.values()) for tf in self.tfs]
        self.avg = (sum(self.lengths) / len(self.lengths)) if self.lengths else 0.0
        df: Counter[str] = Counter()
        for tf in self.tfs:
            df.update(tf.keys())
        n = len(self.tfs)
        self.idf = {t: math.log(1 + (n - f + 0.5) / (f + 0.5)) for t, f in df.items()}

    def scores(self, query: str) -> np.ndarray:
        q = [t for t in tokenize(query) if t in self.idf]
        out = np.zeros(len(self.tfs), dtype=np.float64)
        if not q or not self.avg:
            return out
        for i, tf in enumerate(self.tfs):
            norm = self.k1 * (1 - self.b + self.b * self.lengths[i] / self.avg)
            s = 0.0
            for t in q:
                f = tf.get(t)
                if f:
                    s += self.idf[t] * f * (self.k1 + 1) / (f + norm)
            out[i] = s
        return out


class DenseIndex:
    def __init__(self, vectors: np.ndarray) -> None:
        norms = np.linalg.norm(vectors, axis=1, keepdims=True)
        norms[norms == 0] = 1.0
        self.matrix = (vectors / norms).astype(np.float32)

    def scores(self, query_vector: Sequence[float]) -> np.ndarray:
        q = np.asarray(query_vector, dtype=np.float32)
        n = float(np.linalg.norm(q)) or 1.0
        return np.asarray(self.matrix @ (q / n), dtype=np.float64)


def top_k(scores: np.ndarray, k: int, allowed: np.ndarray | None = None) -> list[tuple[int, float]]:
    s = scores.copy()
    if allowed is not None:
        s[~allowed] = -np.inf
    k = min(k, int(np.isfinite(s).sum()))
    if k <= 0:
        return []
    idx = np.argpartition(-s, k - 1)[:k]
    idx = idx[np.argsort(-s[idx], kind="stable")]
    return [(int(i), float(s[i])) for i in idx if np.isfinite(s[i])]


def rrf(rankings: list[list[int]], k: int = 60) -> list[tuple[int, float]]:
    """Reciprocal Rank Fusion (Cormack dkk., 2009) dengan konstanta k=60."""
    fused: dict[int, float] = {}
    for ranking in rankings:
        for rank, idx in enumerate(ranking, start=1):
            fused[idx] = fused.get(idx, 0.0) + 1.0 / (k + rank)
    return sorted(fused.items(), key=lambda x: (-x[1], x[0]))


def embed_prefixes(model: str | None) -> tuple[str, str]:
    """nomic-embed-text mensyaratkan awalan tugas (model card Nomic); model lain tanpa awalan."""
    if model and "nomic-embed" in model:
        return "search_query: ", "search_document: "
    return "", ""
