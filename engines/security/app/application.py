"""FastAPI application factory."""

from __future__ import annotations

from collections.abc import AsyncIterator, Callable, Iterable
from contextlib import asynccontextmanager

from fastapi import FastAPI

from app import __version__
from app.api.v1 import ai, capabilities, jobs, system, tools, workspace
from app.config.settings import EngineSettings
from app.core.security import LocalAuthMiddleware
from app.core.workspace import Workspace
from app.jobs.store import JobStore
from app.tools.manager import ToolManager


def create_app(
    settings: EngineSettings,
    token: str,
    allowed_hosts: Iterable[str],
    on_ready: Callable[[], None] | None = None,
    request_shutdown: Callable[[], None] | None = None,
) -> FastAPI:
    @asynccontextmanager
    async def lifespan(app: FastAPI) -> AsyncIterator[None]:
        settings.data_dir.mkdir(parents=True, exist_ok=True)
        if on_ready is not None:
            on_ready()
        yield
        app.state.jobs.shutdown()

    app = FastAPI(
        title="CyberNalar AI Engine",
        version=__version__,
        lifespan=lifespan,
        # Dokumentasi interaktif dimatikan: API hanya untuk aplikasi desktop lokal.
        docs_url=None,
        redoc_url=None,
        openapi_url=None,
    )
    app.state.settings = settings
    app.state.request_shutdown = request_shutdown or (lambda: None)
    app.state.workspace = Workspace(settings.workspace_root)
    app.state.jobs = JobStore(timeout_s=settings.import_timeout_s)
    app.state.tools = ToolManager(settings.data_dir)
    app.add_middleware(LocalAuthMiddleware, token=token, allowed_hosts=allowed_hosts)
    app.include_router(system.router)
    app.include_router(capabilities.router)
    app.include_router(workspace.router)
    app.include_router(jobs.router)
    app.include_router(tools.router)
    app.include_router(ai.router)
    return app
