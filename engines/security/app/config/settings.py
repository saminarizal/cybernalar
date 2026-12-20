"""Konfigurasi runtime engine. Tidak ada secret di sini."""

from __future__ import annotations

from pathlib import Path

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict

LOOPBACK_HOST = "127.0.0.1"


class EngineSettings(BaseSettings):
    model_config = SettingsConfigDict(env_prefix="CYBERNALAR_ENGINE_", extra="ignore")

    data_dir: Path = Field(default_factory=lambda: Path.cwd() / "engine-data")
    parent_pid: int | None = None
    log_level: str = "info"
    watchdog_interval_s: float = Field(default=1.0, gt=0, le=10)
    # Akar workspace aktif; dapat juga ditetapkan lewat PUT /v1/workspace saat workspace dibuka.
    workspace_root: Path | None = None
    # Batas waktu parsing per berkas impor (docs/04 §5).
    import_timeout_s: float = Field(default=120.0, gt=0, le=3600)
