"""API job (kontrak IPC v1.2): POST /v1/jobs, GET /v1/jobs/{id}, SSE events, cancel."""

from __future__ import annotations

import asyncio
import json
from collections.abc import AsyncIterator
from typing import Annotated, Any, Literal

from fastapi import APIRouter, Request
from fastapi.responses import JSONResponse, Response, StreamingResponse
from pydantic import BaseModel, ConfigDict, Field, ValidationError

from app.core.problems import ProblemCode, ProblemError, problem_response
from app.importers.base import canonical_json, sha256_hex
from app.importers.registry import FORMATS, FORMATS_BEFORE_1_3
from app.jobs import ai_jobs
from app.jobs.import_job import run_import
from app.jobs.scan_jobs import SCAN_PAYLOADS, run_scan_job
from app.jobs.store import TERMINAL, JobContext, JobStore

router = APIRouter(prefix="/v1", tags=["jobs"])

SUPPORTED_CONTRACTS = ("1.0", "1.1", "1.2", "1.3", "1.4")
UUID = r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$"
SHA256 = r"^[0-9a-f]{64}$"


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)


class ImportLimits(_Strict):
    max_bytes: Annotated[int, Field(ge=1, le=1_073_741_824)]
    max_results: Annotated[int, Field(ge=1, le=1_000_000)]
    max_json_depth: Annotated[int, Field(ge=8, le=256)]


class ImportParsePayload(_Strict):
    source_path: Annotated[str, Field(min_length=1, max_length=512)]
    sha256: Annotated[str, Field(pattern=SHA256)]
    # Diverifikasi terhadap registri importer (kontrak 1.3 menambah format alat 0.2.0).
    expected_format: Annotated[str, Field(min_length=1, max_length=64)] = "auto"
    limits: ImportLimits
    path_bases: Annotated[
        list[Annotated[str, Field(min_length=1, max_length=1024)]], Field(max_length=8)
    ] = []


class JobRequest(_Strict):
    contract: Annotated[str, Field(pattern=r"^1\.[0-9]+$")]
    job_id: Annotated[str, Field(pattern=UUID)]
    kind: Literal[
        "import.parse",
        "ai.analyze",
        "ai.narrate",
        "kb.index",
        "kb.ingest",
        "ai.finding_analysis",
        "ai.correlation_review",
        "ai.assessment_summary",
        "tools.install",
        "scan.run",
        "resilience.run",
    ]
    payload: dict[str, Any]


def _store(request: Request) -> JobStore:
    store: JobStore = request.app.state.jobs
    return store


def _problem(exc: ProblemError) -> JSONResponse:
    return problem_response(exc.code, exc.status, exc.detail, retriable=exc.retriable)


@router.post("/jobs", status_code=202)
async def submit_job(request: Request) -> Response:
    try:
        body = await request.json()
    except (json.JSONDecodeError, UnicodeDecodeError):
        return problem_response(ProblemCode.VALIDATION_FAILED, 400, "The body is not valid JSON.")
    try:
        req = JobRequest.model_validate(body)
    except ValidationError as exc:
        return problem_response(ProblemCode.VALIDATION_FAILED, 400, _first_error(exc))
    if req.contract not in SUPPORTED_CONTRACTS:
        return problem_response(
            ProblemCode.CONTRACT_UNSUPPORTED, 400, f"Supported: {', '.join(SUPPORTED_CONTRACTS)}."
        )
    if req.kind in ai_jobs.PAYLOADS:
        if req.contract in ("1.0", "1.1"):
            return problem_response(
                ProblemCode.CONTRACT_UNSUPPORTED, 400, f"Job {req.kind} requires contract 1.2."
            )
        try:
            ai_payload = ai_jobs.PAYLOADS[req.kind].model_validate(req.payload)
        except ValidationError as exc:
            return problem_response(ProblemCode.VALIDATION_FAILED, 400, _first_error(exc, "/payload"))
        ws = request.app.state.workspace
        credential = request.headers.get("x-cn-provider-credential")
        kind = req.kind

        def ai_worker(ctx: JobContext) -> tuple[dict[str, Any] | None, dict[str, Any] | None]:
            return ai_jobs.run(kind, ctx, ws, ai_payload, credential)

        # Kredensial tidak ikut dalam hash permintaan maupun snapshot job.
        try:
            job, created = _store(request).submit(
                req.job_id, req.kind, sha256_hex(canonical_json(body)), ai_worker, ai_jobs.TIMEOUTS[req.kind]
            )
        except ProblemError as exc:
            return _problem(exc)
        return JSONResponse(status_code=202 if created else 200, content=job.snapshot())
    if req.kind in ("tools.install", "scan.run", "resilience.run"):
        return _submit_scan_job(request, req, body)
    if req.kind != "import.parse":
        # ai.analyze (plug-in XAI-VD) dan ai.narrate (digantikan ai.finding_analysis) belum tersedia.
        return problem_response(
            ProblemCode.NOT_IMPLEMENTED, 501, f"Job {req.kind} is not available in this engine version."
        )
    try:
        payload = ImportParsePayload.model_validate(req.payload)
    except ValidationError as exc:
        return problem_response(ProblemCode.VALIDATION_FAILED, 400, _first_error(exc, "/payload"))
    fmt = payload.expected_format
    if fmt != "auto" and fmt not in {f.format_id for f in FORMATS}:
        return problem_response(
            ProblemCode.VALIDATION_FAILED, 400, f"/payload/expected_format: unknown format {fmt}."
        )
    if fmt != "auto" and fmt not in FORMATS_BEFORE_1_3 and req.contract in ("1.0", "1.1", "1.2"):
        return problem_response(ProblemCode.CONTRACT_UNSUPPORTED, 400, f"Format {fmt} requires contract 1.3.")

    workspace = request.app.state.workspace
    data = payload.model_dump()

    def worker(ctx: JobContext) -> tuple[dict[str, Any] | None, dict[str, Any] | None]:
        return run_import(ctx, workspace, data)

    try:
        job, created = _store(request).submit(req.job_id, req.kind, sha256_hex(canonical_json(body)), worker)
    except ProblemError as exc:
        return _problem(exc)
    return JSONResponse(status_code=202 if created else 200, content=job.snapshot())


@router.get("/jobs/{job_id}")
async def get_job(job_id: str, request: Request) -> Response:
    try:
        return JSONResponse(_store(request).get(job_id).snapshot())
    except ProblemError as exc:
        return _problem(exc)


@router.post("/jobs/{job_id}/cancel")
async def cancel_job(job_id: str, request: Request) -> Response:
    try:
        return JSONResponse(_store(request).cancel(job_id).snapshot())
    except ProblemError as exc:
        return _problem(exc)


@router.get("/jobs/{job_id}/events")
async def job_events(job_id: str, request: Request) -> Response:
    store = _store(request)
    try:
        job = store.get(job_id)
    except ProblemError as exc:
        return _problem(exc)

    async def stream() -> AsyncIterator[bytes]:
        version = -1
        while True:
            if job.version != version:
                version = job.version
                snap = job.snapshot()
                # Event SSE membawa status ringkas; hasil lengkap diambil lewat GET agar event tetap kecil.
                snap.pop("result", None)
                yield f"data: {json.dumps(snap, ensure_ascii=False)}\n\n".encode()
                if job.status in TERMINAL:
                    return
            if await request.is_disconnected():
                return
            await asyncio.to_thread(store.wait_change, job, version, 1.0)

    return StreamingResponse(stream(), media_type="text/event-stream", headers={"Cache-Control": "no-store"})


def _first_error(exc: ValidationError, prefix: str = "") -> str:
    err = exc.errors()[0]
    loc = "/".join(str(p) for p in err.get("loc", ()))
    return f"{prefix}/{loc}: {err.get('msg', 'invalid')}"[:500]


def _submit_scan_job(request: Request, req: JobRequest, body: dict[str, Any]) -> Response:
    """tools.install, scan.run, dan resilience.run (kontrak 1.4, ADR-0025 dan ADR-0026)."""
    if req.contract != "1.4":
        return problem_response(
            ProblemCode.CONTRACT_UNSUPPORTED, 400, f"Job {req.kind} requires contract 1.4."
        )
    try:
        payload = SCAN_PAYLOADS[req.kind].model_validate(req.payload)
    except ValidationError as exc:
        return problem_response(ProblemCode.VALIDATION_FAILED, 400, _first_error(exc, "/payload"))
    state = request.app.state
    kind = req.kind
    data = payload.model_dump()

    def worker(ctx: JobContext) -> tuple[dict[str, Any] | None, dict[str, Any] | None]:
        return run_scan_job(kind, ctx, state.workspace, state.tools, data)

    timeout = float(data["limits"]["timeout_s"]) + 60 if kind in ("scan.run", "resilience.run") else 3600.0
    try:
        job, created = _store(request).submit(
            req.job_id, req.kind, sha256_hex(canonical_json(body)), worker, timeout
        )
    except ProblemError as exc:
        return _problem(exc)
    return JSONResponse(status_code=202 if created else 200, content=job.snapshot())
