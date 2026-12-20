"""Kode error terstandar dan envelope `{"error": {...}}`."""

from __future__ import annotations

from enum import StrEnum
from typing import Any

from fastapi.responses import JSONResponse


class ErrorCode(StrEnum):
    UNAUTHORIZED = "UNAUTHORIZED"
    FORBIDDEN_HOST = "FORBIDDEN_HOST"
    VALIDATION_ERROR = "VALIDATION_ERROR"
    NOT_FOUND = "NOT_FOUND"
    NOT_IMPLEMENTED = "NOT_IMPLEMENTED"
    INTERNAL = "INTERNAL"


def error_response(
    status_code: int,
    code: ErrorCode,
    message: str,
    request_id: str | None = None,
    **extra: Any,
) -> JSONResponse:
    body: dict[str, Any] = {"code": code.value, "message": message, "request_id": request_id}
    body.update(extra)
    return JSONResponse(status_code=status_code, content={"error": body})
