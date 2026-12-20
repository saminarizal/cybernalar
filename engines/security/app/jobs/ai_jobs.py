"""Pekerja job AI dan basis pengetahuan (kontrak 1.2): ai.finding_analysis, ai.correlation_review,
ai.assessment_summary, kb.ingest, kb.index."""

from __future__ import annotations

from dataclasses import replace
from typing import Annotated, Any, Literal

from pydantic import BaseModel, ConfigDict, Field

from app.ai.analysis import Options, analyze_finding, review_correlation, summarize_assessment
from app.ai.providers import make_provider
from app.ai.schemas import FindingInput
from app.api.v1.ai import ProviderSpec
from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.jobs.store import JobContext
from app.kb.ingest import IngestError, fetch, from_local
from app.kb.store import KnowledgeBase


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


class Consent(_Strict):
    consent_id: Annotated[str, Field(pattern=r"^[0-9a-f-]{36}$")]
    expires_at: Annotated[str, Field(min_length=10, max_length=40)]
    data_categories: Annotated[list[str], Field(min_length=1, max_length=10)]


class Retrieval(_Strict):
    enabled: bool = True
    top_k: Annotated[int, Field(ge=1, le=10)] = 4
    mode: Literal["bm25", "dense", "hybrid"] = "hybrid"
    sources: Annotated[list[str], Field(max_length=20)] | None = None


class AnalysisPayload(_Strict):
    provider: ProviderSpec
    embedding_provider: ProviderSpec | None = None
    retrieval: Retrieval = Retrieval()
    seed: int = 7
    temperature: Annotated[float, Field(ge=0, le=1)] = 0.0
    consent: Consent | None = None
    redaction_profile: Literal["standard", "strict"] = "standard"


class FindingAnalysisPayload(AnalysisPayload):
    findings: Annotated[list[FindingInput], Field(min_length=1, max_length=50)]


class CorrelationPayload(AnalysisPayload):
    pairs: Annotated[
        list[Annotated[list[FindingInput], Field(min_length=2, max_length=2)]],
        Field(min_length=1, max_length=20),
    ]


class SummaryItem(_Strict):
    finding_id: Annotated[str, Field(max_length=64)]
    title: Annotated[str, Field(max_length=500)]
    severity: Annotated[str, Field(max_length=20)] = "unknown"
    cwe_ids: Annotated[list[int], Field(max_length=10)] = []
    validation_status: Annotated[str, Field(max_length=40)] = "not_validated"
    ai_hypothesis: Annotated[str | None, Field(max_length=40)] = None


class SummaryPayload(AnalysisPayload):
    assessment_id: Annotated[str, Field(max_length=64)]
    items: Annotated[list[SummaryItem], Field(min_length=1, max_length=200)]


class IngestPayload(_Strict):
    source_id: Annotated[str, Field(pattern=r"^[a-z0-9-]{2,60}$")]
    path: Annotated[str, Field(min_length=1, max_length=512)] | None = None
    allow_network: bool = False
    ids: Annotated[list[Annotated[str, Field(max_length=40)]], Field(max_length=500)] | None = None
    version: Annotated[str, Field(max_length=80)] | None = None
    user_meta: dict[str, str] | None = None


class IndexPayload(_Strict):
    embedding_provider: ProviderSpec | None = None


PAYLOADS: dict[str, type[BaseModel]] = {
    "ai.finding_analysis": FindingAnalysisPayload,
    "ai.correlation_review": CorrelationPayload,
    "ai.assessment_summary": SummaryPayload,
    "kb.ingest": IngestPayload,
    "kb.index": IndexPayload,
}
TIMEOUTS = {
    "ai.finding_analysis": 3600.0,
    "ai.correlation_review": 1800.0,
    "ai.assessment_summary": 900.0,
    "kb.ingest": 900.0,
    "kb.index": 3600.0,
}

Result = tuple[dict[str, Any] | None, dict[str, Any] | None]


def _kb(ws: Workspace) -> KnowledgeBase:
    if ws.root is None:
        raise ProblemError(ProblemCode.WORKSPACE_NOT_SET, 409, "Buka workspace sebelum menjalankan job ini.")
    return KnowledgeBase(ws.root / "kb")


def _options(p: AnalysisPayload) -> Options:
    return Options(
        use_retrieval=p.retrieval.enabled,
        top_k=p.retrieval.top_k,
        retrieval_mode=p.retrieval.mode,
        sources=p.retrieval.sources,
        seed=p.seed,
        temperature=p.temperature,
        consent=p.consent.model_dump() if p.consent else None,
        redaction_profile=p.redaction_profile,
    )


def run(kind: str, ctx: JobContext, ws: Workspace, payload: BaseModel, credential: str | None) -> Result:
    if kind == "kb.ingest":
        return _ingest(ctx, ws, payload)  # type: ignore[arg-type]
    if kind == "kb.index":
        return _index(ctx, ws, payload, credential)  # type: ignore[arg-type]
    assert isinstance(payload, AnalysisPayload)
    provider = make_provider(payload.provider.config(credential))
    embed_provider = None
    try:
        opts = _options(payload)
        if isinstance(payload, FindingAnalysisPayload):
            kb = _kb(ws) if opts.use_retrieval else None
            embedder = None
            if payload.embedding_provider is not None:
                embed_provider = make_provider(payload.embedding_provider.config(None))
                if embed_provider.config.locality != "local":
                    raise ProblemError(
                        ProblemCode.CONSENT_REQUIRED, 403, "Embedding kueri hanya dengan model lokal."
                    )
                embedder = embed_provider.embed
            ctx.stage("analyzing", len(payload.findings))
            out = []
            for i, f in enumerate(payload.findings):
                ctx.cancel.raise_if_cancelled()
                out.append(analyze_finding(provider, f, kb, replace(opts), embedder))
                ctx.progress(i + 1, len(payload.findings))
            return {"analyses": out}, None
        if isinstance(payload, CorrelationPayload):
            ctx.stage("analyzing", len(payload.pairs))
            out = []
            for i, (a, b) in enumerate(payload.pairs):
                ctx.cancel.raise_if_cancelled()
                out.append(review_correlation(provider, a, b, replace(opts)))
                ctx.progress(i + 1, len(payload.pairs))
            return {"analyses": out}, None
        assert isinstance(payload, SummaryPayload)
        ctx.stage("narrating", 1)
        rec = summarize_assessment(
            provider, payload.assessment_id, [i.model_dump() for i in payload.items], opts
        )
        ctx.progress(1, 1)
        return {"analyses": [rec]}, None
    finally:
        provider.close()
        if embed_provider is not None:
            embed_provider.close()


def _ingest(ctx: JobContext, ws: Workspace, p: IngestPayload) -> Result:
    kb = _kb(ws)
    ctx.stage("reading")
    try:
        if p.path:
            meta, version, docs = from_local(p.source_id, ws.resolve(p.path), p.version, p.user_meta)
        elif p.allow_network:
            meta, version, docs = fetch(p.source_id, p.ids)
        else:
            raise ProblemError(
                ProblemCode.VALIDATION_FAILED,
                400,
                "Berikan path berkas atau izinkan jaringan untuk sumber resmi.",
            )
    except (IngestError, KeyError, ValueError) as exc:
        raise ProblemError(ProblemCode.SCHEMA_INVALID, 422, str(exc)[:400]) from exc
    ctx.stage("indexing")
    return {"snapshot": kb.add_snapshot(meta, version, docs), "license": meta.license}, None


def _index(ctx: JobContext, ws: Workspace, p: IndexPayload, credential: str | None) -> Result:
    kb = _kb(ws)
    provider = None
    try:
        embedder, model = None, None
        if p.embedding_provider is not None:
            provider = make_provider(p.embedding_provider.config(credential))
            if provider.config.locality != "local":
                raise ProblemError(
                    ProblemCode.CONSENT_REQUIRED,
                    403,
                    "Indeks vektor hanya dibangun dengan model embedding lokal.",
                )
            embedder, model = provider.embed, provider.config.embed_model or provider.config.model
        ctx.stage("indexing")
        try:
            info = kb.build_index(
                embedder, model, progress=ctx.progress, cancelled=lambda: ctx.cancel.cancelled
            )
        except InterruptedError as exc:
            raise ProblemError(ProblemCode.CANCELLED, 499) from exc
        return {"index": info}, None
    finally:
        if provider is not None:
            provider.close()
