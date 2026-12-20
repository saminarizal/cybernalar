"""Skema masukan dan keluaran terstruktur analisis AI.

Keluaran model memisahkan lima hal yang diminta riset: bukti teramati (`observed_evidence`), inferensi model
(`inferences`, `assessment`), rujukan pendukung (`references_used`), informasi yang hilang
(`missing_information`), dan keterbatasan (`limitations`). Setiap klaim menunjuk ID bukti `E*`, rujukan `R*`,
atau temuan `F*` yang diberikan di prompt; pemeriksaan grounding (grounding.py) menolak ID lain.
"""

from __future__ import annotations

from typing import Annotated, Any, Literal

from pydantic import BaseModel, ConfigDict, Field

Ref = Annotated[str, Field(pattern=r"^[ERF][0-9]{1,3}$")]
ShortText = Annotated[str, Field(min_length=1, max_length=600)]
Hypothesis = Literal["likely_true_positive", "likely_false_positive", "insufficient_evidence"]
Confidence = Literal["low", "medium", "high"]


class _Out(BaseModel):
    model_config = ConfigDict(extra="ignore")


class ObservedEvidence(_Out):
    evidence_id: Ref
    statement: ShortText


class Inference(_Out):
    statement: ShortText
    confidence: Confidence
    based_on: Annotated[list[Ref], Field(max_length=6)] = []


class Assessment(_Out):
    hypothesis: Hypothesis
    rationale: ShortText
    based_on: Annotated[list[Ref], Field(max_length=6)] = []


class CweSuggestion(_Out):
    cwe_id: Annotated[int, Field(ge=1, le=99999)]
    rationale: ShortText
    based_on: Annotated[list[Ref], Field(max_length=6)] = []


class RemediationStep(_Out):
    step: ShortText
    based_on: Annotated[list[Ref], Field(max_length=6)] = []


class FindingAnalysis(_Out):
    summary: ShortText
    observed_evidence: Annotated[list[ObservedEvidence], Field(max_length=8)]
    inferences: Annotated[list[Inference], Field(max_length=6)]
    assessment: Assessment
    cwe_suggestions: Annotated[list[CweSuggestion], Field(max_length=3)] = []
    remediation: Annotated[list[RemediationStep], Field(max_length=6)] = []
    references_used: Annotated[list[Ref], Field(max_length=10)] = []
    missing_information: Annotated[list[ShortText], Field(max_length=6)] = []
    limitations: Annotated[list[ShortText], Field(max_length=5)] = []


class CorrelationReview(_Out):
    relation: Literal["same_root_cause", "related", "unrelated", "insufficient_evidence"]
    rationale: ShortText
    based_on: Annotated[list[Ref], Field(max_length=8)] = []
    missing_information: Annotated[list[ShortText], Field(max_length=4)] = []
    limitations: Annotated[list[ShortText], Field(max_length=4)] = []


class SummaryPoint(_Out):
    statement: ShortText
    based_on: Annotated[list[Ref], Field(max_length=8)] = []


class AssessmentSummary(_Out):
    overview: ShortText
    verified_points: Annotated[list[SummaryPoint], Field(max_length=8)] = []
    hypothesis_points: Annotated[list[SummaryPoint], Field(max_length=8)] = []
    recommended_next_steps: Annotated[list[SummaryPoint], Field(max_length=6)] = []
    missing_information: Annotated[list[ShortText], Field(max_length=6)] = []
    limitations: Annotated[list[ShortText], Field(max_length=5)] = []


TASK_MODELS: dict[str, type[_Out]] = {
    "finding_analysis": FindingAnalysis,
    "correlation_review": CorrelationReview,
    "assessment_summary": AssessmentSummary,
}


def inline_schema(model: type[BaseModel]) -> dict[str, Any]:
    """Skema JSON tanpa $ref: decoding terbatas di sebagian runtime tidak menangani referensi."""
    schema = model.model_json_schema()
    defs = schema.pop("$defs", {})

    def resolve(node: Any) -> Any:
        if isinstance(node, dict):
            if "$ref" in node:
                return resolve(dict(defs[node["$ref"].split("/")[-1]]))
            return {k: resolve(v) for k, v in node.items() if k not in {"title", "default"}}
        if isinstance(node, list):
            return [resolve(v) for v in node]
        return node

    out: dict[str, Any] = resolve(schema)
    return out


# ------------------------------------------------------------------ masukan


class EvidenceItem(BaseModel):
    model_config = ConfigDict(extra="forbid")
    kind: Literal[
        "scanner_result", "code_snippet", "http_exchange", "analyst_note", "related_result", "dependency"
    ]
    source: Annotated[str, Field(max_length=200)]
    text: Annotated[str, Field(min_length=1, max_length=12000)]


class FindingInput(BaseModel):
    model_config = ConfigDict(extra="forbid")
    finding_id: Annotated[str, Field(min_length=1, max_length=64)]
    title: Annotated[str, Field(min_length=1, max_length=500)]
    category: Literal["code", "dependency", "configuration", "web", "desktop_artifact", "other"] = "code"
    cwe_ids: Annotated[list[int], Field(max_length=10)] = []
    reported_severity: Literal["critical", "high", "medium", "low", "info", "unknown"] = "unknown"
    tools: Annotated[list[Annotated[str, Field(max_length=60)]], Field(max_length=10)] = []
    evidence: Annotated[list[EvidenceItem], Field(min_length=1, max_length=20)]
    validation_status: Annotated[str, Field(max_length=40)] = "not_validated"
