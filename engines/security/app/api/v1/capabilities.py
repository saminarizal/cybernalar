"""Daftar modul engine dan status implementasinya.

Sumber kebenaran untuk label "Direncanakan" di UI: modul yang belum dibangun dilaporkan
apa adanya, tidak pernah sebagai tersedia (prinsip "jangan tampilkan fitur palsu").
"""

from __future__ import annotations

from typing import Literal

from fastapi import APIRouter
from pydantic import BaseModel

router = APIRouter(prefix="/v1", tags=["capabilities"])

Status = Literal["available", "planned"]


class Capability(BaseModel):
    id: str
    title: str
    status: Status
    phase: int
    note: str | None = None


CAPABILITIES: tuple[Capability, ...] = (
    Capability(
        id="engine.core", title="Local engine (loopback + token + watchdog)", status="available", phase=1
    ),
    Capability(id="engagement", title="Assignments and authorization records", status="planned", phase=2),
    Capability(
        id="import.sarif",
        title="SARIF 2.1.0 import (generic L1, profiled L2)",
        status="available",
        phase=2,
    ),
    Capability(
        id="import.tools",
        title="Native JSON adapters for Semgrep/Opengrep, Bandit, Trivy, OSV-Scanner, ZAP (L3)",
        status="available",
        phase=3,
    ),
    Capability(id="import.gitleaks", title="Adaptor Gitleaks JSON", status="planned", phase=3),
    Capability(
        id="correlate",
        title="Normalization, fingerprinting, and cross-format/tool correlation",
        status="available",
        phase=3,
        note="Cross-import deduplication is done by the desktop app based on fingerprints.",
    ),
    Capability(
        id="tools.detect",
        title="Detect installed tools (read-only, no scanning)",
        status="available",
        phase=3,
    ),
    Capability(id="enrich", title="Offline enrichment for CWE, KEV, EPSS", status="planned", phase=4),
    Capability(
        id="prioritize",
        title="Contextual priority: TOPSIS (candidate) and prio-v1/severity (baseline), sensitivity",
        status="available",
        phase=4,
        note=(
            "KEV/EPSS need an intel snapshot that has not been loaded (enrich); criteria without data "
            "are marked missing."
        ),
    ),
    Capability(
        id="ai.providers",
        title="Model providers: local Ollama, OpenAI-compatible and 9Router (opt-in, remote)",
        status="available",
        phase=5,
    ),
    Capability(
        id="ai.analysis",
        title=(
            "Evidence-based finding analysis "
            "(explanation, FP hypothesis, CWE, remediation, correlation, summary)"
        ),
        status="available",
        phase=5,
        note="AI hypotheses never change the validation status.",
    ),
    Capability(
        id="kb.rag",
        title=(
            "Versioned RAG knowledge base (CWE, OWASP, NIST SSDF, CVE, GHSA) with BM25/vector/hybrid search"
        ),
        status="available",
        phase=5,
    ),
    Capability(
        id="hypothesis.xaivd",
        title="XAI-VD hypotheses + SHAP/LIME explanations",
        status="planned",
        phase=5,
        note="Waiting for the XAI-VD model specification (D3).",
    ),
    Capability(
        id="validation",
        title="Human validation + audit log",
        status="available",
        phase=5,
        note="Implemented in the desktop app (single database writer).",
    ),
    Capability(
        id="lab",
        title="Experiment framework A-D (engines/security/lab, run via CLI/CI)",
        status="available",
        phase=6,
        note="There is no Lab interface in the desktop app yet.",
    ),
    Capability(id="report", title="PDF/HTML/JSON reports + SARIF export", status="planned", phase=7),
)


class CapabilityList(BaseModel):
    capabilities: list[Capability]


@router.get("/capabilities", response_model=CapabilityList)
async def capabilities() -> CapabilityList:
    return CapabilityList(capabilities=list(CAPABILITIES))
