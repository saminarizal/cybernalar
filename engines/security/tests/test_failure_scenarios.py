"""Skenario gagal dengan jaringan nyata di 127.0.0.1: model tidak tersedia, koneksi putus di tengah respons,
batas waktu, respons rusak atau terlalu besar, laporan impor terpotong, dan job analisis yang gagal sebagian.

Server pengganti di sini adalah soket TCP lokal sungguhan (bukan MockTransport), sehingga jalur kode httpx
yang diuji sama dengan yang dipakai saat Ollama berhenti atau jaringan terputus.
"""

from __future__ import annotations

import json
import socket
import threading
import time
import uuid
from collections.abc import Callable, Iterator
from pathlib import Path
from typing import Any

import pytest
from fastapi.testclient import TestClient

from app.ai.analysis import Options, analyze_finding
from app.ai.providers import MAX_RESPONSE_BYTES, ProviderConfig, make_provider
from app.application import create_app
from app.config.settings import EngineSettings
from app.core.problems import ProblemCode, ProblemError
from app.core.security import new_session_token
from app.importers.base import CancelToken, ImportErrorCode, ImportFailure, Limits, ParseContext
from app.importers.registry import parse_report
from tests.test_ai_analysis import GOOD, finding

FIX = Path(__file__).resolve().parent / "fixtures"
HOST = "127.0.0.1:50004"


def free_port() -> int:
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    port = int(s.getsockname()[1])
    s.close()
    return port


class RawServer:
    """Server TCP satu-utas yang menjalankan `behaviour(conn)` untuk setiap koneksi."""

    def __init__(self, behaviour: Callable[[socket.socket], None]) -> None:
        self.sock = socket.socket()
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.sock.bind(("127.0.0.1", 0))
        self.sock.listen(8)
        self.port = int(self.sock.getsockname()[1])
        self.behaviour = behaviour
        self.connections = 0
        self._stop = False
        self.thread = threading.Thread(target=self._loop, daemon=True)
        self.thread.start()

    def _loop(self) -> None:
        self.sock.settimeout(0.2)
        while not self._stop:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                continue
            self.connections += 1
            try:
                conn.settimeout(5)
                _read_request(conn)
                self.behaviour(conn)
            except OSError:
                pass
            finally:
                conn.close()

    def close(self) -> None:
        self._stop = True
        self.sock.close()
        self.thread.join(timeout=2)

    @property
    def url(self) -> str:
        return f"http://127.0.0.1:{self.port}"


def _read_request(conn: socket.socket) -> bytes:
    data = b""
    while b"\r\n\r\n" not in data:
        chunk = conn.recv(65536)
        if not chunk:
            return data
        data += chunk
    head, _, body = data.partition(b"\r\n\r\n")
    length = 0
    for line in head.split(b"\r\n"):
        if line.lower().startswith(b"content-length:"):
            length = int(line.split(b":")[1])
    while len(body) < length:
        body += conn.recv(65536)
    return head


def http(body: bytes, status: str = "200 OK", length: int | None = None) -> bytes:
    n = len(body) if length is None else length
    return (
        f"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {n}\r\nConnection: close\r\n\r\n".encode()
        + body
    )


@pytest.fixture
def server() -> Iterator[Callable[[Callable[[socket.socket], None]], RawServer]]:
    started: list[RawServer] = []

    def make(behaviour: Callable[[socket.socket], None]) -> RawServer:
        srv = RawServer(behaviour)
        started.append(srv)
        return srv

    yield make
    for s in started:
        s.close()


def provider(url: str, timeout: float = 5.0) -> Any:
    return make_provider(ProviderConfig("ollama", url, "qwen2.5:3b", timeout))


def problem(fn: Callable[[], Any]) -> ProblemError:
    with pytest.raises(ProblemError) as info:
        fn()
    return info.value


# ---------------------------------------------------------------- penyedia model


def test_model_not_running_is_reported_as_unavailable() -> None:
    p = provider(f"http://127.0.0.1:{free_port()}")
    err = problem(lambda: analyze_finding(p, finding(), None, Options(use_retrieval=False)))
    assert err.code is ProblemCode.MODEL_UNAVAILABLE and "ConnectError" in (err.detail or "")


def test_connection_dropped_mid_response_is_unavailable(server: Any) -> None:
    def drop(conn: socket.socket) -> None:
        conn.sendall(http(b'{"message": {"content": "{\\"summ', length=5000))  # tubuh terpotong lalu tutup

    srv = server(drop)
    err = problem(lambda: analyze_finding(provider(srv.url), finding(), None, Options(use_retrieval=False)))
    assert err.code is ProblemCode.MODEL_UNAVAILABLE


def test_connection_reset_without_response_is_unavailable(server: Any) -> None:
    def reset(conn: socket.socket) -> None:
        conn.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, b"\x01\x00\x00\x00\x00\x00\x00\x00")

    srv = server(reset)
    err = problem(lambda: provider(srv.url).list_models())
    assert err.code is ProblemCode.MODEL_UNAVAILABLE


def test_slow_model_hits_timeout(server: Any) -> None:
    def slow(conn: socket.socket) -> None:
        time.sleep(3)

    srv = server(slow)
    started = time.monotonic()
    err = problem(lambda: provider(srv.url, timeout=1.0).list_models())
    assert err.code is ProblemCode.TIMEOUT and time.monotonic() - started < 2.9


@pytest.mark.parametrize(
    ("reply", "code"),
    [
        (http(b"<html>gateway</html>"), ProblemCode.VALIDATION_FAILED),
        (http(b'{"error": "boom"}', "500 Internal Server Error"), ProblemCode.MODEL_UNAVAILABLE),
        (http(b'{"error": "no model"}', "404 Not Found"), ProblemCode.MODEL_UNAVAILABLE),
        (http(b'{"unexpected": true}'), ProblemCode.VALIDATION_FAILED),
    ],
    ids=["not-json", "http-500", "model-missing", "wrong-shape"],
)
def test_broken_chat_responses_are_typed_problems(server: Any, reply: bytes, code: ProblemCode) -> None:
    srv = server(lambda conn: conn.sendall(reply))
    err = problem(lambda: analyze_finding(provider(srv.url), finding(), None, Options(use_retrieval=False)))
    assert err.code is code


def test_oversized_response_is_rejected(server: Any) -> None:
    body = b'{"message": {"content": "' + b"a" * (MAX_RESPONSE_BYTES + 10) + b'"}}'
    srv = server(lambda conn: conn.sendall(http(body)))
    err = problem(lambda: analyze_finding(provider(srv.url), finding(), None, Options(use_retrieval=False)))
    assert err.code is ProblemCode.VALIDATION_FAILED and "batas ukuran" in (err.detail or "")


def test_valid_json_that_breaks_the_schema_twice_is_recorded_not_raised(server: Any) -> None:
    content = json.dumps({"summary": 1})
    reply = http(json.dumps({"model": "m", "message": {"role": "assistant", "content": content}}).encode())
    srv = server(lambda conn: conn.sendall(reply))
    rec = analyze_finding(provider(srv.url), finding(), None, Options(use_retrieval=False))
    assert rec["status"] == "failed" and rec["error_code"] == "model_output_invalid" and srv.connections == 2


# ---------------------------------------------------------------- job analisis lewat API


@pytest.fixture
def api(tmp_path: Path) -> Iterator[tuple[TestClient, dict[str, str]]]:
    token = new_session_token()
    ws = tmp_path / "workspace"
    (ws / "files").mkdir(parents=True)
    app = create_app(EngineSettings(data_dir=tmp_path / "data"), token, [HOST])
    with TestClient(app, base_url=f"http://{HOST}") as client:
        headers = {"Authorization": f"Bearer {token}"}
        client.put("/v1/workspace", headers=headers, json={"root": str(ws)})
        yield client, headers


def run_job(client: TestClient, headers: dict[str, str], url: str, n: int) -> dict[str, Any]:
    f = {
        "finding_id": "f-1",
        "title": "SQL injection",
        "cwe_ids": [89],
        "reported_severity": "high",
        "evidence": [{"kind": "scanner_result", "source": "bandit B608", "text": "Possible SQL injection."}],
    }
    req = {
        "contract": "1.2",
        "job_id": str(uuid.uuid4()),
        "kind": "ai.finding_analysis",
        "payload": {
            "provider": {"kind": "ollama", "base_url": url, "model": "qwen2.5:3b"},
            "findings": [{**f, "finding_id": f"f-{i}"} for i in range(n)],
            "retrieval": {"enabled": False},
        },
    }
    assert client.post("/v1/jobs", headers=headers, json=req).status_code == 202
    for _ in range(400):
        snap: dict[str, Any] = client.get(f"/v1/jobs/{req['job_id']}", headers=headers).json()
        if snap["status"] in ("succeeded", "failed", "cancelled"):
            return snap
        time.sleep(0.02)
    raise AssertionError("job tidak selesai")


def test_analysis_job_with_model_down_fails_with_problem_and_no_result(api: Any) -> None:
    client, headers = api
    snap = run_job(client, headers, f"http://127.0.0.1:{free_port()}", 2)
    assert snap["status"] == "failed" and snap["error"]["code"] == "model_unavailable"
    assert (snap["progress"]["done"] == 0 and "result" not in snap) or not snap.get("result")


def test_network_lost_after_first_finding_fails_the_job(api: Any, server: Any) -> None:
    good = http(
        json.dumps({"model": "m", "message": {"role": "assistant", "content": json.dumps(GOOD)}}).encode()
    )
    calls = {"n": 0}

    def first_then_drop(conn: socket.socket) -> None:
        calls["n"] += 1
        if calls["n"] == 1:
            conn.sendall(good)
        # koneksi berikutnya ditutup tanpa respons: jaringan/penyedia hilang di tengah job

    srv = server(first_then_drop)
    client, headers = api
    snap = run_job(client, headers, srv.url, 2)
    assert snap["status"] == "failed" and snap["error"]["code"] == "model_unavailable"
    assert snap["progress"]["done"] == 1


# ---------------------------------------------------------------- laporan impor rusak


@pytest.mark.parametrize("fraction", [0.1, 0.5, 0.97])
def test_truncated_report_is_rejected_not_partially_imported(fraction: float) -> None:
    data = (FIX / "bandit/bandit.json").read_bytes()
    cut = data[: int(len(data) * fraction)]
    with pytest.raises(ImportFailure) as info:
        parse_report(cut, "bandit.json", ParseContext(Limits(), CancelToken()))
    assert info.value.code in (ImportErrorCode.SCHEMA_INVALID, ImportErrorCode.UNSUPPORTED_FORMAT)


def test_random_bytes_report_is_rejected() -> None:
    import random

    rnd = random.Random(20261223)
    for _ in range(20):
        blob = bytes(rnd.getrandbits(8) for _ in range(rnd.randint(1, 4096)))
        with pytest.raises(ImportFailure):
            parse_report(blob, "x.json", ParseContext(Limits(), CancelToken()))


@pytest.mark.xfail(
    strict=True,
    reason="DEF-QA-01: model_unavailable (koneksi ditolak/putus) tidak ditandai retriable; kode yang sama dipakai "
    "untuk kredensial ditolak dan model tidak ada, jadi perlu dipisah sebelum ditandai retriable.",
)
def test_job_error_marks_transient_model_failures_as_retriable(api: Any) -> None:
    """Penyedia mati atau jaringan putus bersifat sementara; kesalahan seharusnya dapat dicoba ulang."""
    client, headers = api
    snap = run_job(client, headers, f"http://127.0.0.1:{free_port()}", 1)
    assert snap["error"]["retriable"] is True
