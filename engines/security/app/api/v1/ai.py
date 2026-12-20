"""API AI sinkron (kontrak 1.2): uji koneksi dan daftar model penyedia, katalog dan pencarian basis
pengetahuan, serta perhitungan prioritas. Pekerjaan panjang (analisis, ingest, indeks) memakai /v1/jobs.

Kredensial penyedia hanya diterima lewat header X-CN-Provider-Credential dan tidak pernah dicatat.
"""

from __future__ import annotations

from dataclasses import asdict
from typing import Annotated, Any, Literal

from fastapi import APIRouter, Request
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import JSONResponse, Response
from pydantic import BaseModel, ConfigDict, Field, ValidationError

from app.ai.providers import ProviderConfig, make_provider, test_connection
from app.core.problems import ProblemCode, ProblemError, problem_response
from app.kb.sources import SOURCES
from app.kb.store import KnowledgeBase
from app.prioritization.criteria import FindingFacts, describe
from app.prioritization.mcdm import PrioritizationRequest, prioritize

router = APIRouter(prefix="/v1", tags=["ai"])
CREDENTIAL_HEADER = "x-cn-provider-credential"


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


class ProviderSpec(_Strict):
    kind: Literal["ollama", "openai_compatible", "9router"]
    base_url: Annotated[str, Field(pattern=r"^https?://[^\s]+$", max_length=300)]
    model: Annotated[str, Field(min_length=1, max_length=200)]
    embed_model: Annotated[str | None, Field(max_length=200)] = None
    timeout_s: Annotated[float, Field(ge=5, le=900)] = 120.0
    context_length: Annotated[int, Field(ge=2048, le=131072)] = 8192
    think: bool | None = None

    def config(self, credential: str | None) -> ProviderConfig:
        return ProviderConfig(
            self.kind,
            self.base_url,
            self.model,
            self.timeout_s,
            credential,
            self.embed_model,
            self.context_length,
            self.think,
        )


class ProviderRequest(_Strict):
    provider: ProviderSpec


class KbSearchRequest(_Strict):
    query: Annotated[str, Field(min_length=2, max_length=2000)]
    k: Annotated[int, Field(ge=1, le=20)] = 5
    mode: Literal["bm25", "dense", "hybrid"] = "hybrid"
    sources: Annotated[list[str], Field(max_length=20)] | None = None
    embedding_provider: ProviderSpec | None = None


class FactsModel(_Strict):
    finding_id: Annotated[str, Field(min_length=1, max_length=64)]
    reported_severity: Literal["critical", "high", "medium", "low", "info", "unknown"] = "unknown"
    cvss_base: Annotated[float | None, Field(ge=0, le=10)] = None
    kev: bool | None = None
    epss: Annotated[float | None, Field(ge=0, le=1)] = None
    asset_criticality: Annotated[int | None, Field(ge=1, le=5)] = None
    validation_status: Annotated[str, Field(max_length=40)] = "not_validated"
    tool_confidence: Literal["high", "medium", "low"] | None = None
    tool_count: Annotated[int, Field(ge=1, le=50)] = 1
    ai_hypothesis: (
        Literal["likely_true_positive", "likely_false_positive", "insufficient_evidence"] | None
    ) = None


class PrioritizeRequest(_Strict):
    findings: Annotated[list[FactsModel], Field(min_length=1, max_length=5000)]
    method: Literal["topsis", "prio_v1", "severity_only"] = "topsis"
    weighting: Literal["equal", "entropy", "ahp", "custom"] = "equal"
    custom_weights: dict[str, float] | None = None
    ahp_pairwise: Annotated[list[list[float]], Field(max_length=4)] | None = None
    missing: Literal["mean", "worst", "best"] = "mean"
    use_ai_hypothesis: bool = True
    with_sensitivity: bool = False
    top_k: Annotated[int, Field(ge=1, le=100)] = 10


def _first_error(exc: ValidationError) -> str:
    err = exc.errors()[0]
    return f"/{'/'.join(str(p) for p in err.get('loc', ()))}: {err.get('msg', 'tidak valid')}"[:500]


async def _body(request: Request, model: type[BaseModel]) -> Any:
    try:
        return model.model_validate(await request.json())
    except ValidationError as exc:
        raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, _first_error(exc)) from exc
    except ValueError as exc:
        raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Body bukan JSON yang valid.") from exc


def kb_for(request: Request) -> KnowledgeBase:
    root = request.app.state.workspace.root
    if root is None:
        raise ProblemError(
            ProblemCode.WORKSPACE_NOT_SET, 409, "Buka workspace sebelum memakai basis pengetahuan."
        )
    return KnowledgeBase(root / "kb")


def _wrap(fn: Any) -> Any:
    async def handler(request: Request) -> Response:
        try:
            return JSONResponse(await fn(request))
        except ProblemError as exc:
            return problem_response(exc.code, exc.status, exc.detail)

    handler.__name__ = fn.__name__
    return handler


async def provider_test(request: Request) -> dict[str, Any]:
    req = await _body(request, ProviderRequest)
    provider = make_provider(req.provider.config(request.headers.get(CREDENTIAL_HEADER)))
    try:
        return await run_in_threadpool(test_connection, provider)
    finally:
        provider.close()


async def provider_models(request: Request) -> dict[str, Any]:
    req = await _body(request, ProviderRequest)
    provider = make_provider(req.provider.config(request.headers.get(CREDENTIAL_HEADER)))
    try:
        models = await run_in_threadpool(provider.list_models)
        running = await run_in_threadpool(provider.running)
        return {
            "locality": provider.config.locality,
            "models": [asdict(m) for m in models],
            "running": running,
        }
    finally:
        provider.close()


async def kb_catalog(request: Request) -> dict[str, Any]:
    kb = kb_for(request)
    return {
        "registry": [asdict(s) for s in SOURCES.values()],
        "catalog": kb.catalog(),
        "snapshot_id": kb.snapshot_id(),
        "active_versions": kb.active_versions(),
    }


async def kb_search(request: Request) -> dict[str, Any]:
    req = await _body(request, KbSearchRequest)
    kb = kb_for(request)
    embedder = None
    provider = None
    if req.embedding_provider is not None:
        provider = make_provider(req.embedding_provider.config(request.headers.get(CREDENTIAL_HEADER)))
        if provider.config.locality != "local":
            raise ProblemError(
                ProblemCode.CONSENT_REQUIRED, 403, "Pencarian hanya memakai model embedding lokal."
            )
        embedder = provider.embed
    try:
        hits = await run_in_threadpool(kb.search, req.query, req.k, req.mode, req.sources, embedder)
    except LookupError as exc:
        raise ProblemError(ProblemCode.MODEL_UNAVAILABLE, 409, str(exc)) from exc
    finally:
        if provider is not None:
            provider.close()
    return {
        "snapshot_id": kb.snapshot_id(),
        "hits": [{"rank": h.rank, "score": h.score, "signals": h.signals, **h.chunk} for h in hits],
    }


async def prioritize_endpoint(request: Request) -> dict[str, Any]:
    req = await _body(request, PrioritizeRequest)
    try:
        result = await run_in_threadpool(
            prioritize,
            PrioritizationRequest(
                facts=[FindingFacts(**f.model_dump()) for f in req.findings],
                method=req.method,
                weighting=req.weighting,
                custom_weights=req.custom_weights,
                ahp_pairwise=req.ahp_pairwise,
                missing=req.missing,
                use_ai_hypothesis=req.use_ai_hypothesis,
                with_sensitivity=req.with_sensitivity,
                top_k=req.top_k,
            ),
        )
    except ValueError as exc:
        raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, str(exc)) from exc
    result["criteria_definitions"] = describe()
    return result


router.add_api_route("/ai/providers/test", _wrap(provider_test), methods=["POST"])
router.add_api_route("/ai/providers/models", _wrap(provider_models), methods=["POST"])
router.add_api_route("/kb", _wrap(kb_catalog), methods=["GET"])
router.add_api_route("/kb/search", _wrap(kb_search), methods=["POST"])
router.add_api_route("/prioritize", _wrap(prioritize_endpoint), methods=["POST"])
