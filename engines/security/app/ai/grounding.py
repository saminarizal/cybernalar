"""Pemeriksaan grounding keluaran model terhadap bukti dan rujukan yang benar-benar diberikan.

Pemeriksaan ini deterministik dan tidak memakai model. Ia tidak membuktikan bahwa klaim benar; ia memastikan
klaim menunjuk bahan yang ada, menandai klaim tanpa dasar, dan menghitung metrik yang dipakai eksperimen.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Any

_WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]{3,}")
_STOP = frozenset(
    "this that with from have been there their which would could should about into code line file uses using "
    "value values input data function call called calls does when where while scanner "
    "finding reported".split()
)


def _tokens(text: str) -> set[str]:
    return {t.lower() for t in _WORD.findall(text)} - _STOP


def support_ratio(statement: str, evidence_text: str) -> float:
    """Bagian kata isi pernyataan yang muncul di teks bukti (0..1). Proksi kasar, bukan verifikasi
    semantik."""
    words = _tokens(statement)
    if not words:
        return 0.0
    ev = _tokens(evidence_text)
    return round(len(words & ev) / len(words), 3)


@dataclass(slots=True)
class GroundingReport:
    cited: int = 0
    valid: int = 0
    rejected_items: list[dict[str, Any]] = field(default_factory=list)
    flags: list[dict[str, Any]] = field(default_factory=list)
    metrics: dict[str, float | int | None] = field(default_factory=dict)

    def as_dict(self) -> dict[str, Any]:
        return {
            "citations_total": self.cited,
            "citations_valid": self.valid,
            "citation_validity": round(self.valid / self.cited, 3) if self.cited else None,
            "rejected_items": self.rejected_items,
            "flags": self.flags,
            "metrics": self.metrics,
        }


class Grounder:
    def __init__(
        self,
        evidence: dict[str, str],
        references: dict[str, str],
        findings: dict[str, str] | None = None,
        known_cwes: set[int] | None = None,
    ) -> None:
        self.evidence = evidence
        self.references = references
        self.findings = findings or {}
        self.known_cwes = known_cwes
        self.report = GroundingReport()

    def _valid_ids(self, ids: list[str], where: str) -> list[str]:
        keep = []
        for ref in ids:
            self.report.cited += 1
            if ref in self.evidence or ref in self.references or ref in self.findings:
                self.report.valid += 1
                if ref not in keep:
                    keep.append(ref)
            else:
                self.report.flags.append({"where": where, "flag": "unknown_id", "id": ref})
        return keep

    def finding_analysis(self, out: dict[str, Any]) -> dict[str, Any]:
        observed = []
        supports = []
        for i, item in enumerate(out.get("observed_evidence", [])):
            eid = item["evidence_id"]
            self.report.cited += 1
            if eid not in self.evidence:
                self.report.rejected_items.append(
                    {"where": f"observed_evidence[{i}]", "reason": "unknown_evidence_id", "item": item}
                )
                continue
            self.report.valid += 1
            ratio = support_ratio(item["statement"], self.evidence[eid])
            supports.append(ratio)
            item = {**item, "support_ratio": ratio}
            if ratio < 0.3:
                self.report.flags.append(
                    {"where": f"observed_evidence[{i}]", "flag": "weak_textual_support", "ratio": ratio}
                )
            observed.append(item)
        out["observed_evidence"] = observed

        grounded = 0
        for i, inf in enumerate(out.get("inferences", [])):
            inf["based_on"] = self._valid_ids(inf.get("based_on", []), f"inferences[{i}]")
            inf["grounded"] = bool(inf["based_on"])
            grounded += inf["grounded"]
            if not inf["grounded"]:
                self.report.flags.append({"where": f"inferences[{i}]", "flag": "ungrounded_inference"})

        assess = out["assessment"]
        assess["based_on"] = self._valid_ids(assess.get("based_on", []), "assessment")
        assess["grounded"] = bool(assess["based_on"])

        for i, cwe in enumerate(out.get("cwe_suggestions", [])):
            cwe["based_on"] = self._valid_ids(cwe.get("based_on", []), f"cwe_suggestions[{i}]")
            cwe["known_cwe"] = None if self.known_cwes is None else cwe["cwe_id"] in self.known_cwes
            if cwe["known_cwe"] is False:
                self.report.flags.append(
                    {"where": f"cwe_suggestions[{i}]", "flag": "cwe_not_in_catalog", "cwe": cwe["cwe_id"]}
                )

        referenced = 0
        for i, step in enumerate(out.get("remediation", [])):
            step["based_on"] = self._valid_ids(step.get("based_on", []), f"remediation[{i}]")
            step["referenced"] = any(r in self.references for r in step["based_on"])
            referenced += step["referenced"]
            if not step["referenced"]:
                self.report.flags.append(
                    {"where": f"remediation[{i}]", "flag": "remediation_without_reference"}
                )

        refs = [r for r in out.get("references_used", []) if r in self.references]
        dropped = [r for r in out.get("references_used", []) if r not in self.references]
        self.report.cited += len(out.get("references_used", []))
        self.report.valid += len(refs)
        for r in dropped:
            self.report.flags.append({"where": "references_used", "flag": "unknown_reference", "id": r})
        out["references_used"] = refs

        n_inf, n_rem = len(out.get("inferences", [])), len(out.get("remediation", []))
        self.report.metrics = {
            "observed_items": len(observed),
            "observed_support_mean": round(sum(supports) / len(supports), 3) if supports else None,
            "inference_grounded_rate": round(grounded / n_inf, 3) if n_inf else None,
            "remediation_referenced_rate": round(referenced / n_rem, 3) if n_rem else None,
            "assessment_grounded": int(assess["grounded"]),
        }
        return out

    def correlation_review(self, out: dict[str, Any]) -> dict[str, Any]:
        out["based_on"] = self._valid_ids(out.get("based_on", []), "correlation")
        out["grounded"] = bool(out["based_on"])
        return out

    def assessment_summary(self, out: dict[str, Any], confirmed: set[str]) -> dict[str, Any]:
        verified = []
        moved = []
        for i, pt in enumerate(out.get("verified_points", [])):
            pt["based_on"] = self._valid_ids(pt.get("based_on", []), f"verified_points[{i}]")
            if pt["based_on"] and all(r in confirmed for r in pt["based_on"] if r.startswith("F")):
                verified.append(pt)
            else:
                # Butir yang tidak sepenuhnya didukung temuan terkonfirmasi tidak boleh tampil sebagai fakta.
                self.report.flags.append({"where": f"verified_points[{i}]", "flag": "moved_to_hypothesis"})
                moved.append(pt)
        out["verified_points"] = verified
        hyp = []
        for i, pt in enumerate(out.get("hypothesis_points", []) + moved):
            pt["based_on"] = self._valid_ids(pt.get("based_on", []), f"hypothesis_points[{i}]")
            hyp.append(pt)
        out["hypothesis_points"] = hyp
        for i, pt in enumerate(out.get("recommended_next_steps", [])):
            pt["based_on"] = self._valid_ids(pt.get("based_on", []), f"recommended_next_steps[{i}]")
        return out
