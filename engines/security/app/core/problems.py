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
    ProblemCode.VALIDATION_FAILED: "Permintaan tidak valid",
    ProblemCode.CONTRACT_UNSUPPORTED: "Versi kontrak tidak didukung",
    ProblemCode.PATH_OUTSIDE_WORKSPACE: "Path di luar workspace",
    ProblemCode.HASH_MISMATCH: "Hash berkas tidak cocok",
    ProblemCode.TOO_LARGE: "Berkas melebihi batas",
    ProblemCode.UNSUPPORTED_FORMAT: "Format tidak didukung",
    ProblemCode.SCHEMA_INVALID: "Struktur laporan tidak valid",
    ProblemCode.NOT_IMPLEMENTED: "Jenis job belum diimplementasikan",
    ProblemCode.CONSENT_REQUIRED: "Persetujuan pengiriman data diperlukan",
    ProblemCode.MODEL_OUTPUT_INVALID: "Keluaran model tidak sesuai skema",
    ProblemCode.WORKSPACE_NOT_SET: "Workspace belum ditetapkan",
    ProblemCode.CONFLICT: "job_id dipakai ulang dengan isi berbeda",
    ProblemCode.NOT_FOUND: "Job tidak ditemukan",
    ProblemCode.TIMEOUT: "Batas waktu terlampaui",
    ProblemCode.CANCELLED: "Job dibatalkan",
    ProblemCode.INTERNAL: "Galat internal engine",
}

RETRIABLE = frozenset({ProblemCode.TIMEOUT, ProblemCode.INTERNAL, ProblemCode.WORKSPACE_NOT_SET})


def problem(
    code: ProblemCode, status: int, detail: str | None = None, json_pointer: str | None = None
) -> dict[str, Any]:
    body: dict[str, Any] = {
        "type": f"urn:cybernalar:ipc:{code.value}",
        "title": TITLES.get(code, code.value),
        "status": status,
        "code": code.value,
        "retriable": code in RETRIABLE,
    }
    if detail:
        body["detail"] = detail[:2000]
    if json_pointer:
        body["json_pointer"] = json_pointer
    return body


def problem_response(
    code: ProblemCode, status: int, detail: str | None = None, json_pointer: str | None = None
) -> JSONResponse:
    return JSONResponse(
        status_code=status,
        content=problem(code, status, detail, json_pointer),
        media_type="application/problem+json",
    )


class ProblemError(Exception):
    def __init__(self, code: ProblemCode, status: int, detail: str | None = None) -> None:
        super().__init__(detail or code.value)
        self.code = code
        self.status = status
        self.detail = detail
