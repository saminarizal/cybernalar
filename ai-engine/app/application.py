"""FastAPI application factory."""

from __future__ import annotations

from collections.abc import AsyncIterator, Callable, Iterable
from contextlib import asynccontextmanager

from fastapi import FastAPI

from app import __version__
from app.api.v1 import capabilities, system
from app.config.settings import EngineSettings
from app.core.security import LocalAuthMiddleware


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
    app.add_middleware(LocalAuthMiddleware, token=token, allowed_hosts=allowed_hosts)
    app.include_router(system.router)
    app.include_router(capabilities.router)
    return app
