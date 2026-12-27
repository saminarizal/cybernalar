"""GET /v1/tools: ketersediaan alat eksternal dan format yang dapat diimpor (kontrak 1.1)."""

from __future__ import annotations

from typing import Any

from fastapi import APIRouter, Request
from fastapi.concurrency import run_in_threadpool

from app.importers.registry import FORMATS
from app.tools.catalog import host_platform, inventory

router = APIRouter(prefix="/v1", tags=["tools"])


@router.get("/tools")
async def tools(request: Request, probe_versions: bool = False) -> dict[str, Any]:
    manager = request.app.state.tools
    return {
        "platform": host_platform(),
        "orchestration": "managed" if manager.platform and manager.manifest else "not_available",
        "managed_platform": manager.platform,
        "managed": await run_in_threadpool(manager.status),
        "tools": await run_in_threadpool(inventory, probe_versions),
        "formats": [
            {
                "id": f.format_id,
                "tool": f.tool,
                "support_level": f.support_level,
                "produced_by": f.produced_by,
            }
            for f in FORMATS
        ],
    }
