"""Kontrak plug-in engine (docs/02 §4), PLUGIN_API = 1.

Phase 1 hanya mendefinisikan antarmuka dan aturan invarian. Belum ada implementasi
importer, enricher, atau model: semuanya berstatus "planned" di /v1/capabilities.
"""

from __future__ import annotations

from collections.abc import Iterator
from dataclasses import dataclass, field
from enum import StrEnum
from pathlib import Path
from typing import Protocol, runtime_checkable


@dataclass(frozen=True, slots=True)
class SourceFile:
    """Berkas hasil pemindaian yang diimpor. Diperlakukan sebagai masukan tidak tepercaya (ADR-0009)."""

    path: Path
    sha256: str
    size_bytes: int


@dataclass(frozen=True, slots=True)
class Location:
    file: str | None = None
    start_line: int | None = None
    end_line: int | None = None
    url: str | None = None
    package: str | None = None  # mis. "requests@2.31.0" untuk temuan SCA


@dataclass(frozen=True, slots=True)
class RawFinding:
    """Temuan apa adanya dari alat; severity alat disimpan tanpa diubah (docs/04 §3)."""

    tool: str
    tool_version: str | None
    rule_id: str
    message: str
    severity_raw: str | None
    location: Location
    cwe: tuple[str, ...] = ()
    fingerprint: str | None = None


@runtime_checkable
class Importer(Protocol):
    plugin_id: str

    def detect(self, head: bytes, filename: str) -> float:
        """Keyakinan 0..1 bahwa berkas ini format milik importer ini."""
        ...

    def parse(self, source: SourceFile) -> Iterator[RawFinding]: ...


class HypothesisLabel(StrEnum):
    LIKELY_TRUE_POSITIVE = "likely_true_positive"
    LIKELY_FALSE_POSITIVE = "likely_false_positive"
    INSUFFICIENT_EVIDENCE = "insufficient_evidence"  # abstain
    OUT_OF_MODEL_SCOPE = "out_of_model_scope"


DECISIVE_LABELS = frozenset({HypothesisLabel.LIKELY_TRUE_POSITIVE, HypothesisLabel.LIKELY_FALSE_POSITIVE})


@dataclass(frozen=True, slots=True)
class Attribution:
    """Kontribusi satu fitur/token terhadap keluaran model (SHAP atau LIME)."""

    feature: str
    weight: float
    method: str  # "shap" | "lime"


@dataclass(frozen=True, slots=True)
class Hypothesis:
    """Hipotesis AI — tidak pernah final (docs/03 §4.1, ADR-0004, ADR-0006)."""

    label: HypothesisLabel
    model_id: str
    model_version: str
    score: float | None = None
    attributions: tuple[Attribution, ...] = field(default_factory=tuple)

    def __post_init__(self) -> None:
        if not self.model_id or not self.model_version:
            raise ValueError("hypothesis must name its model and version")
        if self.score is not None and not 0.0 <= self.score <= 1.0:
            raise ValueError("score must be within [0, 1]")
        if self.label in DECISIVE_LABELS:
            if self.score is None:
                raise ValueError("a decisive hypothesis needs a score")
            if not self.attributions:
                raise ValueError("a decisive hypothesis needs SHAP/LIME attributions (ADR-0006)")


@runtime_checkable
class HypothesisModel(Protocol):
    model_id: str
    model_version: str

    def predict(self, finding: RawFinding, code_context: str | None) -> Hypothesis: ...
