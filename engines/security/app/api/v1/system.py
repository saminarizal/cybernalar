"""Endpoint sistem: health, hardware, process, shutdown."""

from __future__ import annotations

import os
import platform
import shutil
import sys
import time
from typing import Literal

import psutil
from fastapi import APIRouter, Request
from pydantic import BaseModel

from app import PLUGIN_API, __version__

router = APIRouter(prefix="/v1", tags=["system"])

_STARTED = time.monotonic()


class Health(BaseModel):
    status: Literal["ok"]
    version: str
    api: Literal["v1"]
    plugin_api: int
    uptime_s: float
    python: str


class Hardware(BaseModel):
    os: str
    os_version: str
    machine: str
    cpu_logical: int | None
    cpu_physical: int | None
    ram_total_mb: int
    disk_free_mb: int


class ProcessStats(BaseModel):
    """Pemakaian sumber daya proses engine ini saja (bukan seluruh sistem)."""

    pid: int
    rss_mb: float
    cpu_percent: float | None  # None pada panggilan pertama: belum ada interval pembanding
    threads: int
    uptime_s: float


@router.get("/health", response_model=Health)
async def health() -> Health:
    return Health(
        status="ok",
        version=__version__,
        api="v1",
        plugin_api=PLUGIN_API,
        uptime_s=round(time.monotonic() - _STARTED, 3),
        python=sys.version.split()[0],
    )


@router.get("/system/hardware", response_model=Hardware)
def hardware(request: Request) -> Hardware:
    data_dir = request.app.state.settings.data_dir
    return Hardware(
        os=platform.system(),
        os_version=platform.version(),
        machine=platform.machine(),
        cpu_logical=psutil.cpu_count(logical=True),
        cpu_physical=psutil.cpu_count(logical=False),
        ram_total_mb=psutil.virtual_memory().total // (1024 * 1024),
        disk_free_mb=shutil.disk_usage(data_dir if os.path.exists(data_dir) else ".").free // (1024 * 1024),
    )


_PROC: psutil.Process | None = None


@router.get("/system/process", response_model=ProcessStats)
def process_stats() -> ProcessStats:
    global _PROC
    first = _PROC is None
    if _PROC is None:
        _PROC = psutil.Process(os.getpid())
    with _PROC.oneshot():
        cpu = _PROC.cpu_percent(interval=None)
        rss = _PROC.memory_info().rss
        threads = _PROC.num_threads()
    return ProcessStats(
        pid=_PROC.pid,
        rss_mb=round(rss / (1024 * 1024), 1),
        cpu_percent=None if first else round(cpu, 1),
        threads=threads,
        uptime_s=round(time.monotonic() - _STARTED, 3),
    )


@router.post("/system/shutdown", status_code=202)
async def shutdown(request: Request) -> dict[str, str]:
    request.app.state.request_shutdown()
    return {"status": "shutting_down"}
