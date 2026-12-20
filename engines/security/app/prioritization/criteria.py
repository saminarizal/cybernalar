"""Kriteria prioritas tanpa tumpang tindih (docs/16 §2).

Kandidat dari permintaan riset digabung agar tidak dihitung dua kali:
- C1 technical_severity   = severity teknis; CVSS dari CNA bila ada, jika tidak severity alat dipetakan
ke titik
                            tengah pita kualitatif CVSS v3.x. CVSS dan severity alat TIDAK dipakai bersamaan.
- C2 exploitation_evidence = bukti eksploitasi di luar (CISA KEV = 1, selain itu probabilitas EPSS). Ini yang
                            menjadi "urgensi remediasi"; tenggat KEV tidak ditambahkan lagi sebagai kriteria.
- C3 asset_criticality    = kekritisan aset/dampak bisnis yang dinilai analis (1-5). "Dampak bisnis" dan
                            "kekritisan aset" mengukur hal yang sama sehingga digabung.
- C4 evidence_confidence  = keyakinan bahwa temuan nyata: keputusan manusia bila ada, jika tidak gabungan
                            keyakinan alat, korelasi lintas alat, dan hipotesis AI. Status validasi
                            dipakai di sini
                            dan sebagai gerbang pengecualian, bukan sebagai kriteria kelima.
Semua kriteria berarah benefit (nilai lebih tinggi = prioritas lebih tinggi).
"""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Any, Literal

CRITERIA: tuple[str, ...] = (
    "technical_severity",
    "exploitation_evidence",
    "asset_criticality",
    "evidence_confidence",
)
# Skala tetap untuk normalisasi absolut prio-v1 (tidak bergantung pada himpunan temuan).
SCALES: dict[str, tuple[float, float]] = {
    "technical_severity": (0.0, 10.0),
    "exploitation_evidence": (0.0, 1.0),
    "asset_criticality": (1.0, 5.0),
    "evidence_confidence": (0.0, 1.0),
}
# Titik tengah pita kualitatif CVSS v3.x: Critical 9.0-10.0, High 7.0-8.9, Medium 4.0-6.9, Low 0.1-3.9,
# None 0.0.
SEVERITY_MIDPOINT = {"critical": 9.5, "high": 7.95, "medium": 5.45, "low": 2.0, "info": 0.0}
TOOL_CONFIDENCE = {"high": 0.8, "medium": 0.5, "low": 0.2}
AI_HYPOTHESIS = {"likely_true_positive": 0.8, "insufficient_evidence": 0.5, "likely_false_positive": 0.2}
EXCLUDED = {
    "false_positive": "Positif palsu (keputusan analis)",
    "not_applicable": "Tidak berlaku (keputusan analis)",
    "duplicate": "Duplikat dari temuan lain",
    "risk_accepted": "Risiko diterima (keputusan analis)",
    "fixed_verified": "Perbaikan terverifikasi",
}


@dataclass(slots=True)
class FindingFacts:
    finding_id: str
    reported_severity: Literal["critical", "high", "medium", "low", "info", "unknown"] = "unknown"
    cvss_base: float | None = None
    kev: bool | None = None
    epss: float | None = None
    asset_criticality: int | None = None
    validation_status: str = "not_validated"
    tool_confidence: Literal["high", "medium", "low"] | None = None
    tool_count: int = 1
    ai_hypothesis: str | None = None


@dataclass(slots=True)
class CriterionValues:
    values: dict[str, float | None]
    provenance: dict[str, str] = field(default_factory=dict)


def extract(f: FindingFacts, use_ai: bool = True) -> CriterionValues:
    v: dict[str, float | None] = {}
    p: dict[str, str] = {}
    if f.cvss_base is not None:
        v["technical_severity"], p["technical_severity"] = float(f.cvss_base), "cvss_cna"
    elif f.reported_severity in SEVERITY_MIDPOINT:
        v["technical_severity"] = SEVERITY_MIDPOINT[f.reported_severity]
        p["technical_severity"] = "tool_severity_band_midpoint"
    else:
        v["technical_severity"], p["technical_severity"] = None, "missing"
    if f.kev:
        v["exploitation_evidence"], p["exploitation_evidence"] = 1.0, "cisa_kev"
    elif f.epss is not None:
        v["exploitation_evidence"], p["exploitation_evidence"] = float(f.epss), "epss"
    else:
        v["exploitation_evidence"], p["exploitation_evidence"] = None, "missing"
    if f.asset_criticality is not None:
        v["asset_criticality"], p["asset_criticality"] = float(f.asset_criticality), "analyst_rating"
    else:
        v["asset_criticality"], p["asset_criticality"] = None, "missing"
    if f.validation_status == "confirmed":
        v["evidence_confidence"], p["evidence_confidence"] = 1.0, "human_confirmed"
    else:
        signals: list[tuple[str, float]] = []
        if f.tool_confidence in TOOL_CONFIDENCE:
            signals.append(("tool_confidence", TOOL_CONFIDENCE[f.tool_confidence]))
        signals.append(("corroboration", 0.8 if f.tool_count >= 2 else 0.5))
        if use_ai and f.ai_hypothesis in AI_HYPOTHESIS:
            signals.append(("ai_hypothesis", AI_HYPOTHESIS[f.ai_hypothesis]))
        if f.validation_status == "needs_more_evidence":
            signals.append(("needs_more_evidence", 0.4))
        v["evidence_confidence"] = round(sum(s for _, s in signals) / len(signals), 4)
        p["evidence_confidence"] = "mean(" + ",".join(n for n, _ in signals) + ")"
    return CriterionValues(v, p)


def describe() -> list[dict[str, Any]]:
    return [
        {
            "id": "technical_severity",
            "label": "Severity teknis",
            "source": "CVSS dari CNA, atau severity alat (titik tengah pita CVSS)",
            "direction": "benefit",
        },
        {
            "id": "exploitation_evidence",
            "label": "Bukti eksploitasi",
            "source": "CISA KEV (1) atau EPSS",
            "direction": "benefit",
        },
        {
            "id": "asset_criticality",
            "label": "Kekritisan aset / dampak bisnis",
            "source": "Penilaian analis 1-5",
            "direction": "benefit",
        },
        {
            "id": "evidence_confidence",
            "label": "Keyakinan bukti",
            "source": "Keputusan analis; jika belum, keyakinan alat, korelasi, hipotesis AI",
            "direction": "benefit",
        },
    ]
