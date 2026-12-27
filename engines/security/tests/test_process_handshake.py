"""Integrasi: jalankan proses engine nyata, baca handshake, panggil API, uji watchdog dan shutdown."""

from __future__ import annotations

import json
import subprocess
import sys
import time
from collections.abc import Iterator
from pathlib import Path

import httpx
import psutil
import pytest

ENGINE_CMD = [sys.executable, "-m", "app.main"]
ROOT = Path(__file__).resolve().parents[1]


def _spawn(parent_pid: int, data_dir: Path) -> subprocess.Popen[str]:
    return subprocess.Popen(
        [*ENGINE_CMD, "--data-dir", str(data_dir), "--parent-pid", str(parent_pid), "--log-level", "warning"],
        cwd=ROOT,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )


def _read_handshake(proc: subprocess.Popen[str]) -> dict[str, object]:
    assert proc.stdout is not None
    line = proc.stdout.readline()
    assert line, f"engine exited without handshake: {proc.stderr.read() if proc.stderr else ''}"
    return json.loads(line)


@pytest.fixture
def fake_parent() -> Iterator[subprocess.Popen[bytes]]:
    p = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(120)"])
    yield p
    if p.poll() is None:
        p.kill()


def test_handshake_and_authenticated_call(tmp_path: Path, fake_parent: subprocess.Popen[bytes]) -> None:
    proc = _spawn(fake_parent.pid, tmp_path)
    try:
        hs = _read_handshake(proc)
        assert hs["cybernalar_engine"] == "ready" and hs["api"] == "v1"
        assert hs["contract_versions"] == ["1.0", "1.1", "1.2", "1.3", "1.4"]
        port, token = int(hs["port"]), str(hs["token"])  # type: ignore[call-overload]

        base = f"http://127.0.0.1:{port}"
        assert httpx.get(f"{base}/v1/health").status_code == 401
        r = httpx.get(f"{base}/v1/health", headers={"Authorization": f"Bearer {token}"})
        assert r.status_code == 200 and r.json()["status"] == "ok"

        # Hanya loopback. Di Windows python.exe venv adalah launcher; socket dimiliki proses anak.
        root = psutil.Process(proc.pid)
        tree = [root, *root.children(recursive=True)]
        listeners = [
            c.laddr for p in tree for c in p.net_connections(kind="inet") if c.status == psutil.CONN_LISTEN
        ]
        assert listeners and all(addr.ip == "127.0.0.1" for addr in listeners)

        r = httpx.post(f"{base}/v1/system/shutdown", headers={"Authorization": f"Bearer {token}"})
        assert r.status_code == 202
        proc.wait(timeout=10)
        assert proc.stderr is not None
        assert token not in proc.stderr.read(), "token must never reach the log"
    finally:
        if proc.poll() is None:
            proc.kill()


def test_engine_exits_when_parent_dies(tmp_path: Path, fake_parent: subprocess.Popen[bytes]) -> None:
    proc = _spawn(fake_parent.pid, tmp_path)
    try:
        _read_handshake(proc)
        fake_parent.kill()
        fake_parent.wait()
        t0 = time.monotonic()
        proc.wait(timeout=10)
        assert time.monotonic() - t0 <= 5.0, "engine must stop within 5 s after the parent exits"
    finally:
        if proc.poll() is None:
            proc.kill()
