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
        id="engine.core", title="Engine lokal (loopback + token + watchdog)", status="available", phase=1
    ),
    Capability(id="engagement", title="Penugasan dan catatan otorisasi", status="planned", phase=2),
    Capability(
        id="import.sarif",
        title="Impor SARIF 2.1.0 (generik L1, berprofil L2)",
        status="available",
        phase=2,
    ),
    Capability(
        id="import.tools",
        title="Adaptor JSON asli Semgrep/Opengrep, Bandit, Trivy, OSV-Scanner, ZAP (L3)",
        status="available",
        phase=3,
    ),
    Capability(id="import.gitleaks", title="Adaptor Gitleaks JSON", status="planned", phase=3),
    Capability(
        id="correlate",
        title="Normalisasi, fingerprint, dan korelasi lintas format/alat",
        status="available",
        phase=3,
        note="Deduplikasi lintas impor dilakukan aplikasi desktop berdasarkan fingerprint.",
    ),
    Capability(
        id="tools.detect",
        title="Deteksi alat terpasang (hanya baca, tanpa pemindaian)",
        status="available",
        phase=3,
    ),
    Capability(id="enrich", title="Pengayaan luring CWE, KEV, EPSS", status="planned", phase=4),
    Capability(
        id="prioritize",
        title="Prioritas kontekstual: TOPSIS (kandidat) dan prio-v1/severity (baseline), sensitivitas",
        status="available",
        phase=4,
        note=(
            "KEV/EPSS memerlukan snapshot intel yang belum dimuat (enrich); kriteria tanpa data "
            "ditandai hilang."
        ),
    ),
    Capability(
        id="ai.providers",
        title="Penyedia model: Ollama lokal, OpenAI-compatible dan 9Router (opt-in, jarak jauh)",
        status="available",
        phase=5,
    ),
    Capability(
        id="ai.analysis",
        title=(
            "Analisis temuan berbasis bukti (penjelasan, hipotesis FP, CWE, remediasi, korelasi, ringkasan)"
        ),
        status="available",
        phase=5,
        note="Hipotesis AI tidak pernah mengubah status validasi.",
    ),
    Capability(
        id="kb.rag",
        title="Basis pengetahuan RAG berversi (CWE, OWASP, NIST SSDF, CVE, GHSA) dengan BM25/vektor/hibrida",
        status="available",
        phase=5,
    ),
    Capability(
        id="hypothesis.xaivd",
        title="Hipotesis XAI-VD + penjelasan SHAP/LIME",
        status="planned",
        phase=5,
        note="Menunggu spesifikasi model XAI-VD (D3).",
    ),
    Capability(
        id="validation",
        title="Validasi manusia + audit log",
        status="available",
        phase=5,
        note="Diimplementasikan di aplikasi desktop (penulis tunggal database).",
    ),
    Capability(
        id="lab",
        title="Kerangka eksperimen A-D (engines/security/lab, dijalankan via CLI/CI)",
        status="available",
        phase=6,
        note="Belum ada antarmuka Lab di aplikasi desktop.",
    ),
    Capability(id="report", title="Laporan PDF/HTML/JSON + ekspor SARIF", status="planned", phase=7),
)


class CapabilityList(BaseModel):
    capabilities: list[Capability]


@router.get("/capabilities", response_model=CapabilityList)
async def capabilities() -> CapabilityList:
    return CapabilityList(capabilities=list(CAPABILITIES))
