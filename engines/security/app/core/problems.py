"""RFC 9457 problem details untuk API job (kontrak IPC `problem`)."""

from __future__ import annotations

from enum import StrEnum
from typing import Any

from fastapi.responses import JSONResponse


class ProblemCode(StrEnum):
    UNAUTHORIZED = "unauthorized"
    BAD_HOST = "bad_host"
    CONTRACT_UNSUPPORTED = "contract_unsupported"
    VALIDATION_FAILED = "validation_failed"
    PATH_OUTSIDE_WORKSPACE = "path_outside_workspace"
    HASH_MISMATCH = "hash_mismatch"
    TOO_LARGE = "too_large"
    UNSUPPORTED_FORMAT = "unsupported_format"
    SCHEMA_INVALID = "schema_invalid"
    MODEL_UNAVAILABLE = "model_unavailable"
    CONSENT_REQUIRED = "consent_required"
    MODEL_OUTPUT_INVALID = "model_output_invalid"
    NOT_IMPLEMENTED = "not_implemented"
    WORKSPACE_NOT_SET = "workspace_not_set"
    CONFLICT = "conflict"
    NOT_FOUND = "not_found"
    TIMEOUT = "timeout"
    CANCELLED = "cancelled"
    INTERNAL = "internal"


TITLES: dict[ProblemCode, str] = {
    ProblemCode.VALIDATION_FAILED: "Invalid request",
    ProblemCode.CONTRACT_UNSUPPORTED: "Unsupported contract version",
    ProblemCode.PATH_OUTSIDE_WORKSPACE: "Path outside the workspace",
    ProblemCode.HASH_MISMATCH: "File hash does not match",
    ProblemCode.TOO_LARGE: "File exceeds the limit",
    ProblemCode.UNSUPPORTED_FORMAT: "Unsupported format",
    ProblemCode.SCHEMA_INVALID: "Invalid report structure",
    ProblemCode.NOT_IMPLEMENTED: "Job type not implemented yet",
    ProblemCode.CONSENT_REQUIRED: "Data transfer consent required",
    ProblemCode.MODEL_OUTPUT_INVALID: "Model output does not match the schema",
    ProblemCode.WORKSPACE_NOT_SET: "Workspace not set",
    ProblemCode.CONFLICT: "job_id reused with different content",
    ProblemCode.NOT_FOUND: "Job not found",
    ProblemCode.TIMEOUT: "Time limit exceeded",
    ProblemCode.CANCELLED: "Job cancelled",
    ProblemCode.INTERNAL: "Galat internal engine",
}

RETRIABLE = frozenset({ProblemCode.TIMEOUT, ProblemCode.INTERNAL, ProblemCode.WORKSPACE_NOT_SET})


def problem(
    code: ProblemCode,
    status: int,
    detail: str | None = None,
    json_pointer: str | None = None,
    retriable: bool | None = None,
) -> dict[str, Any]:
    body: dict[str, Any] = {
        "type": f"urn:cybernalar:ipc:{code.value}",
        "title": TITLES.get(code, code.value),
        "status": status,
        "code": code.value,
        "retriable": code in RETRIABLE if retriable is None else retriable,
    }
    if detail:
        body["detail"] = detail[:2000]
    if json_pointer:
        body["json_pointer"] = json_pointer
    return body


def problem_response(
    code: ProblemCode,
    status: int,
    detail: str | None = None,
    json_pointer: str | None = None,
    retriable: bool | None = None,
) -> JSONResponse:
    return JSONResponse(
        status_code=status,
        content=problem(code, status, detail, json_pointer, retriable),
        media_type="application/problem+json",
    )


class ProblemError(Exception):
    """`retriable` menimpa aturan per kode bila satu kode punya penyebab sementara dan tetap (DEF-QA-01)."""

    def __init__(
        self, code: ProblemCode, status: int, detail: str | None = None, retriable: bool | None = None
    ) -> None:
        super().__init__(detail or code.value)
        self.code = code
        self.status = status
        self.detail = detail
        self.retriable = retriable
