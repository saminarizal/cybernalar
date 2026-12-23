"""PUT/DELETE /v1/workspace: aplikasi desktop menetapkan akar workspace yang aktif (kontrak 1.1)."""

from __future__ import annotations

from pathlib import Path

from fastapi import APIRouter, Request
from fastapi.responses import JSONResponse, Response
from pydantic import BaseModel, ConfigDict, Field, ValidationError

from app.core.problems import ProblemCode, ProblemError, problem_response

router = APIRouter(prefix="/v1", tags=["workspace"])


class WorkspaceRequest(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)
    root: str = Field(min_length=1, max_length=1024)


@router.put("/workspace")
async def set_workspace(request: Request) -> Response:
    try:
        req = WorkspaceRequest.model_validate(await request.json())
    except (ValidationError, ValueError):
        return problem_response(
            ProblemCode.VALIDATION_FAILED, 400, 'The body must be {"root": "<absolute path>"}.'
        )
    try:
        request.app.state.workspace.set_root(Path(req.root))
    except ProblemError as exc:
        return problem_response(exc.code, exc.status, exc.detail)
    return JSONResponse({"configured": True})


@router.get("/workspace")
async def get_workspace(request: Request) -> Response:
    return JSONResponse({"configured": request.app.state.workspace.root is not None})


@router.delete("/workspace")
async def clear_workspace(request: Request) -> Response:
    request.app.state.workspace.clear()
    return JSONResponse({"configured": False})
