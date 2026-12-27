"""Job `tools.install` dan `scan.run` (kontrak 1.4, ADR-0025)."""

from __future__ import annotations

from typing import Annotated, Any, Literal

from pydantic import BaseModel, ConfigDict, Field

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.jobs.store import JobContext
from app.scans.runner import CODE_TOOLS, TOOL_DEPENDENCIES, WEB_TOOLS, run_scan
from app.tools.manager import ToolManager

ScannerId = Literal["opengrep", "gitleaks", "trivy", "osv-scanner", "zap", "nuclei"]
Host = Annotated[str, Field(min_length=1, max_length=253, pattern=r"^[A-Za-z0-9.:\-\[\]]+$")]


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


class InstallPayload(_Strict):
    scanners: Annotated[list[ScannerId], Field(min_length=1, max_length=6)]
    consent_downloads: Literal[True]


class ScanTarget(_Strict):
    path: Annotated[str, Field(min_length=1, max_length=4096)] | None = None
    url: Annotated[str, Field(min_length=8, max_length=2048, pattern=r"^https?://")] | None = None


class ScanNetwork(_Strict):
    tool_data: bool = False
    osv_api: bool = False
    target: bool = False


class ScanLimits(_Strict):
    timeout_s: Annotated[int, Field(ge=30, le=14400)] = 1800
    max_duration_min: Annotated[int, Field(ge=1, le=60)] = 10
    rate_per_s: Annotated[int, Field(ge=1, le=20)] = 5


class ScanPayload(_Strict):
    tool_id: ScannerId
    target: ScanTarget
    allowed_hosts: Annotated[list[Host], Field(max_length=32)] = []
    network: ScanNetwork = ScanNetwork()
    limits: ScanLimits = ScanLimits()
    output_dir: Annotated[str, Field(min_length=1, max_length=512)]


SCAN_PAYLOADS: dict[str, type[_Strict]] = {"tools.install": InstallPayload, "scan.run": ScanPayload}


def run_scan_job(
    kind: str, ctx: JobContext, workspace: Workspace, tools: ToolManager, payload: dict[str, Any]
) -> tuple[dict[str, Any] | None, dict[str, Any] | None]:
    if kind == "scan.run":
        return run_scan(ctx, workspace, tools, payload)
    return _install(ctx, tools, payload)


def _install(ctx: JobContext, tools: ToolManager, payload: dict[str, Any]) -> tuple[dict[str, Any], None]:
    wanted: list[str] = []
    for scanner in payload["scanners"]:
        wanted.extend(TOOL_DEPENDENCIES[scanner])
    order = tools.install_order(wanted)
    total = sum(tools.artifact(t).size for t in order if not tools.is_installed(t))
    installed = []
    base = 0
    for tool_id in order:
        ctx.stage("downloading", total=total or None)

        def progress(done: int, _size: int | None, start: int = base) -> None:
            ctx.progress(start + done, total or None)

        def cancelled() -> bool:
            return ctx.cancel.cancelled

        was = tools.is_installed(tool_id)
        result = tools.install(tool_id, progress, cancelled)
        if not was:
            base += tools.artifact(tool_id).size
        installed.append(result)
        if ctx.cancel.cancelled:
            raise ProblemError(ProblemCode.CANCELLED, 499, "Installation stopped.")
    return {"installed": installed, "platform": tools.platform}, None


__all__ = ["CODE_TOOLS", "SCAN_PAYLOADS", "WEB_TOOLS", "run_scan_job"]
