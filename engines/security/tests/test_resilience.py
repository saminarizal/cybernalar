"""Uji ketahanan (ADR-0026): gerbang, batas keras, circuit breaker, dan impor hasilnya.

Target uji adalah server HTTP lokal sementara di 127.0.0.1; tidak ada jaringan luar.
"""

from __future__ import annotations

import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any

import pytest

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.registry import detect
from app.resilience import runner


class _Ctx:
    def __init__(self) -> None:
        self.cancel = CancelToken()
        self.stages: list[str] = []

    def stage(self, stage: str, total: int | None = None) -> None:
        self.stages.append(stage)

    def progress(self, done: int, total: int | None) -> None:
        pass


def _server(handler: type[BaseHTTPRequestHandler]) -> tuple[ThreadingHTTPServer, int]:
    httpd = ThreadingHTTPServer(("127.0.0.1", 0), handler)
    threading.Thread(target=httpd.serve_forever, daemon=True).start()
    return httpd, httpd.server_address[1]


class _Ok(BaseHTTPRequestHandler):
    def do_GET(self) -> None:
        self.send_response(200)
        self.end_headers()
        self.wfile.write(b"ok")

    def log_message(self, *_a: Any) -> None:
        pass


class _Down(BaseHTTPRequestHandler):
    def do_GET(self) -> None:
        self.send_response(500)
        self.end_headers()
        self.wfile.write(b"err")

    def log_message(self, *_a: Any) -> None:
        pass


@pytest.fixture
def ws(tmp_path: Path) -> Workspace:
    (tmp_path / "scans").mkdir()
    return Workspace(tmp_path)


def _payload(port: int, **over: Any) -> dict[str, Any]:
    payload: dict[str, Any] = {
        "target": {"url": f"http://127.0.0.1:{port}/"},
        "allowed_hosts": ["127.0.0.1"],
        "network": {"target": True},
        "limits": {
            "start_rps": 5,
            "step_rps": 10,
            "step_seconds": 1,
            "max_rps": 25,
            "max_concurrency": 10,
            "duration_s": 8,
            "timeout_s": 60,
        },
        "breaker": {"error_rate": 0.5, "latency_multiple": 5.0},
        "connection_probe": {"enabled": True, "max_connections": 10, "hold_s": 2},
        "output_dir": "scans/resilience-1",
    }
    payload.update(over)
    return payload


def test_host_outside_scope_is_refused(ws: Workspace) -> None:
    req = runner.parse_request(_payload(80, allowed_hosts=["example.com"]))
    with pytest.raises(ProblemError) as err:
        runner.check_target(req)
    assert err.value.status == 403


def test_network_permission_required(ws: Workspace) -> None:
    req = runner.parse_request(_payload(80, network={"target": False}))
    with pytest.raises(ProblemError) as err:
        runner.check_target(req)
    assert err.value.code is ProblemCode.CONSENT_REQUIRED


def test_hard_limits_cannot_be_exceeded() -> None:
    req = runner.parse_request(
        _payload(
            80,
            limits={
                "max_rps": 100000,
                "max_concurrency": 100000,
                "duration_s": 100000,
                "step_seconds": 100000,
            },
        )
    )
    assert req.max_rps == runner.MAX_RPS
    assert req.max_concurrency == runner.MAX_CONCURRENCY
    assert req.duration_s == runner.MAX_DURATION_S
    assert req.step_seconds == 120


def test_breaker_cannot_be_loosened() -> None:
    req = runner.parse_request(_payload(80, breaker={"error_rate": 0.99, "latency_multiple": 100.0}))
    assert req.error_breaker == runner.DEFAULT_ERROR_BREAKER
    assert req.latency_breaker == runner.DEFAULT_LATENCY_BREAKER


def test_healthy_target_reports_no_rate_limiting_and_imports(ws: Workspace) -> None:
    httpd, port = _server(_Ok)
    try:
        result, _ = runner.run_resilience(_Ctx(), ws, _payload(port))
    finally:
        httpd.shutdown()
    assert result["exit_code"] == 0
    out = result["outputs"][0]
    assert out["expected_format"] == "resilience-json"
    report = json.loads(ws.resolve(out["path"]).read_text())
    ids = {f["id"] for f in report["findings"]}
    assert "resilience.no_rate_limiting" in ids
    assert report["steps"] and report["steps"][0]["sent"] > 0

    # Importer mengenali dan mem-parse laporan ini.
    document = json.loads(ws.resolve(out["path"]).read_text())
    match = detect(document, "resilience.json")
    assert match is not None and match[0].format_id == "resilience-json"
    parsed = match[0].parse(document, ParseContext(Limits(), CancelToken()))
    assert parsed.results and all(r.finding_type == "web" for r in parsed.results)
    assert any(r.rule_id == "resilience.no_rate_limiting" for r in parsed.results)


def test_circuit_breaker_stops_on_a_failing_target(ws: Workspace) -> None:
    httpd, port = _server(_Down)
    try:
        result, _ = runner.run_resilience(_Ctx(), ws, _payload(port))
    finally:
        httpd.shutdown()
    report = json.loads(ws.resolve(result["outputs"][0]["path"]).read_text())
    assert report["circuit_breaker"]["tripped"] is True
    assert report["circuit_breaker"]["at_rps"] is not None
    ids = {f["id"] for f in report["findings"]}
    assert "resilience.capacity_degradation" in ids


def test_payload_conforms_to_ipc_schema() -> None:
    import json
    from pathlib import Path as _Path

    from jsonschema import Draft202012Validator

    schema = json.loads(
        (_Path(__file__).resolve().parents[3] / "contracts/ipc/v1/ipc-v1.schema.json").read_text(encoding="utf-8")
    )
    sub = {"$schema": schema["$schema"], "$defs": schema["$defs"], "$ref": "#/$defs/resilienceRunRequest"}
    validator = Draft202012Validator(sub)
    validator.validate(_payload(8080))
    # Batas keras ditolak oleh skema (bukan hanya di-clamp oleh runner).
    bad = _payload(8080, limits={"max_rps": 100000})
    assert list(validator.iter_errors(bad))
