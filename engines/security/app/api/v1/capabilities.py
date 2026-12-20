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
    Capability(id="prioritize", title="Prioritas transparan (prio-v1)", status="planned", phase=4),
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
    Capability(id="lab", title="Lab riset dan eksperimen", status="planned", phase=6),
    Capability(id="report", title="Laporan PDF/HTML/JSON + ekspor SARIF", status="planned", phase=7),
)


class CapabilityList(BaseModel):
    capabilities: list[Capability]


@router.get("/capabilities", response_model=CapabilityList)
async def capabilities() -> CapabilityList:
    return CapabilityList(capabilities=list(CAPABILITIES))
