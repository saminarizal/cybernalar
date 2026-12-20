# CyberNalar AI Engine

Proses Python lokal yang dijalankan oleh aplikasi desktop CyberNalar. Engine hanya mendengarkan
`127.0.0.1` pada port acak dan setiap request wajib membawa token sesi (ADR-0010).

## Status (Phase 1)
Tersedia: engine inti (handshake, token, cek `Host`, watchdog proses induk), `/v1/health`,
`/v1/system/hardware`, `/v1/system/process`, `/v1/system/shutdown`, `/v1/capabilities`.
Kontrak plug-in (`app/plugins/contracts.py`) sudah ditetapkan, tetapi **belum ada** importer,
pengaya, atau model: semuanya berstatus `planned` di `/v1/capabilities`.

## Pengembangan
```bash
uv sync --locked
uv run ruff check . && uv run ruff format --check . && uv run mypy && uv run pytest
```

Menjalankan aplikasi desktop dengan engine dari source:
```bash
# Windows (PowerShell)
$env:CYBERNALAR_ENGINE_PYTHON = "$PWD\.venv\Scripts\python.exe"
$env:CYBERNALAR_ENGINE_DIR = "$PWD"
# macOS
export CYBERNALAR_ENGINE_PYTHON="$PWD/.venv/bin/python"
export CYBERNALAR_ENGINE_DIR="$PWD"
```
Tanpa kedua variabel itu, aplikasi menampilkan status "belum dikonfigurasi" — tidak ada engine palsu.
