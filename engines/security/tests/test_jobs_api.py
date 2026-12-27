"""API job, workspace, dan alat: idempotensi, path aman, hash, pembatalan, kontrak IPC 1.1."""

from __future__ import annotations

import hashlib
import json
import os
import shutil
import stat
import sys
import time
import uuid
from collections.abc import Iterator
from pathlib import Path
from typing import Any

import pytest
from fastapi.testclient import TestClient
from jsonschema import Draft202012Validator

from app.application import create_app
from app.config.settings import EngineSettings
from app.core.security import new_session_token

HOST = "127.0.0.1:50002"
FIX = Path(__file__).resolve().parent / "fixtures"
SCHEMA = json.loads(
    (Path(__file__).resolve().parents[3] / "contracts/ipc/v1/ipc-v1.schema.json").read_text(encoding="utf-8")
)
LIMITS = {"max_bytes": 268_435_456, "max_results": 500_000, "max_json_depth": 64}


def validator(defname: str) -> Draft202012Validator:
    sub = {"$schema": SCHEMA["$schema"], "$defs": SCHEMA["$defs"], "$ref": f"#/$defs/{defname}"}
    return Draft202012Validator(sub)


@pytest.fixture
def env(tmp_path: Path) -> Iterator[tuple[TestClient, dict[str, str], Path]]:
    token = new_session_token()
    ws = tmp_path / "workspace"
    (ws / "files" / "imports").mkdir(parents=True)
    app = create_app(EngineSettings(data_dir=tmp_path / "data"), token, [HOST])
    with TestClient(app, base_url=f"http://{HOST}") as client:
        headers = {"Authorization": f"Bearer {token}"}
        assert client.put("/v1/workspace", headers=headers, json={"root": str(ws)}).json() == {
            "configured": True
        }
        yield client, headers, ws


def stage(ws: Path, fixture: str) -> tuple[str, str]:
    data = (FIX / fixture).read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    rel = f"files/imports/{digest}"
    (ws / rel).write_bytes(data)
    return rel, digest


def request(rel: str, digest: str, **extra: Any) -> dict[str, Any]:
    payload = {"source_path": rel, "sha256": digest, "expected_format": "auto", "limits": LIMITS, **extra}
    return {"contract": "1.1", "job_id": str(uuid.uuid4()), "kind": "import.parse", "payload": payload}


def wait(client: TestClient, headers: dict[str, str], job_id: str, timeout: float = 30) -> dict[str, Any]:
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        body: dict[str, Any] = client.get(f"/v1/jobs/{job_id}", headers=headers).json()
        if body["status"] in {"succeeded", "failed", "cancelled"}:
            return body
        time.sleep(0.05)
    raise AssertionError("job tidak selesai")


@pytest.mark.parametrize(
    "fixture",
    [
        "bandit/bandit.json",
        "semgrep/semgrep.sarif",
        "trivy/trivy-fs.json",
        "osv-scanner/osv.json",
        "zap/zap.json",
        "zap/zap.sarif",
    ],
)
def test_import_job_result_conforms_to_contract(
    env: tuple[TestClient, dict[str, str], Path], fixture: str
) -> None:
    client, headers, ws = env
    rel, digest = stage(ws, fixture)
    req = request(
        rel, digest, path_bases=["/home/runner/work/cybernalar/cybernalar/tests/sample-apps/vuln-python/"]
    )
    assert not list(validator("jobRequest").iter_errors(req))
    resp = client.post("/v1/jobs", headers=headers, json=req)
    assert resp.status_code == 202
    assert not list(validator("jobStatus").iter_errors(resp.json()))
    body = wait(client, headers, req["job_id"])
    assert body["status"] == "succeeded", body
    errors = list(validator("jobStatus").iter_errors(body))
    assert not errors, errors[0].message
    result_errors = list(validator("importParseResult").iter_errors(body["result"]))
    assert not result_errors, f"{result_errors[0].json_path}: {result_errors[0].message}"
    assert body["result"]["source"]["sha256_verified"] is True
    assert body["result"]["candidate_findings"]


def test_job_id_is_idempotency_key(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, ws = env
    rel, digest = stage(ws, "bandit/bandit.json")
    req = request(rel, digest)
    assert client.post("/v1/jobs", headers=headers, json=req).status_code == 202
    again = client.post("/v1/jobs", headers=headers, json=req)
    assert again.status_code == 200 and again.json()["job_id"] == req["job_id"]
    changed = {**req, "payload": {**req["payload"], "expected_format": "bandit-json"}}
    conflict = client.post("/v1/jobs", headers=headers, json=changed)
    assert conflict.status_code == 409 and conflict.json()["code"] == "conflict"


@pytest.mark.parametrize(
    ("source_path", "code"),
    [
        ("../outside.json", "validation_failed"),  # ditolak pola kontrak sebelum resolusi path
        ("/etc/passwd", "validation_failed"),
        ("files/imports/missing", "validation_failed"),
    ],
)
def test_bad_paths(env: tuple[TestClient, dict[str, str], Path], source_path: str, code: str) -> None:
    client, headers, _ = env
    req = request(source_path, "a" * 64)
    resp = client.post("/v1/jobs", headers=headers, json=req)
    body = resp.json() if resp.status_code != 202 else wait(client, headers, req["job_id"])["error"]
    assert body["code"] in {code, "path_outside_workspace"}


@pytest.mark.skipif(sys.platform == "win32", reason="symlink memerlukan hak khusus di Windows")
def test_symlink_escaping_workspace_is_rejected(
    env: tuple[TestClient, dict[str, str], Path], tmp_path: Path
) -> None:
    client, headers, ws = env
    secret = tmp_path / "secret.json"
    secret.write_text("{}")
    os.symlink(secret, ws / "files" / "imports" / "link.json")
    req = request("files/imports/link.json", hashlib.sha256(b"{}").hexdigest())
    client.post("/v1/jobs", headers=headers, json=req)
    body = wait(client, headers, req["job_id"])
    assert body["status"] == "failed" and body["error"]["code"] == "path_outside_workspace"


def test_hash_mismatch(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, ws = env
    rel, _ = stage(ws, "bandit/bandit.json")
    req = request(rel, "b" * 64)
    client.post("/v1/jobs", headers=headers, json=req)
    body = wait(client, headers, req["job_id"])
    assert body["error"]["code"] == "hash_mismatch" and not body["error"]["retriable"]


def test_unsupported_format_problem(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, ws = env
    rel, digest = stage(ws, "bandit/manifest.json")
    req = request(rel, digest)
    client.post("/v1/jobs", headers=headers, json=req)
    body = wait(client, headers, req["job_id"])
    assert body["status"] == "failed" and body["error"]["code"] == "unsupported_format"
    assert not list(validator("problem").iter_errors(body["error"]))


def test_unimplemented_kind_and_unknown_contract(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, _ = env
    req = {"contract": "1.1", "job_id": str(uuid.uuid4()), "kind": "ai.analyze", "payload": {}}
    resp = client.post("/v1/jobs", headers=headers, json=req)
    assert resp.status_code == 501 and resp.json()["code"] == "not_implemented"
    req["contract"] = "1.9"
    assert client.post("/v1/jobs", headers=headers, json=req).json()["code"] == "contract_unsupported"


def test_unknown_payload_field_rejected(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, _ = env
    req = request("files/imports/x", "a" * 64, scan_target="https://example.com")
    resp = client.post("/v1/jobs", headers=headers, json=req)
    assert resp.status_code == 400 and resp.json()["code"] == "validation_failed"


def test_workspace_required(tmp_path: Path) -> None:
    token = new_session_token()
    app = create_app(EngineSettings(data_dir=tmp_path), token, [HOST])
    with TestClient(app, base_url=f"http://{HOST}") as client:
        headers = {"Authorization": f"Bearer {token}"}
        req = request("files/imports/x", "a" * 64)
        client.post("/v1/jobs", headers=headers, json=req)
        body = wait(client, headers, req["job_id"])
        assert body["error"]["code"] == "workspace_not_set" and body["error"]["retriable"]
        bad = client.put("/v1/workspace", headers=headers, json={"root": "relative/path"})
        assert bad.status_code == 400


def test_cancel_and_events(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, ws = env
    rel, digest = stage(ws, "osv-scanner/osv.json")
    req = request(rel, digest)
    client.post("/v1/jobs", headers=headers, json=req)
    cancelled = client.post(f"/v1/jobs/{req['job_id']}/cancel", headers=headers).json()
    final = wait(client, headers, req["job_id"])
    assert final["status"] in {"cancelled", "succeeded"}  # boleh selesai lebih dulu daripada sinyal batal
    assert cancelled["job_id"] == req["job_id"]
    with client.stream("GET", f"/v1/jobs/{req['job_id']}/events", headers=headers) as stream:
        events = [json.loads(line[5:]) for line in stream.iter_lines() if line.startswith("data:")]
    assert events and events[-1]["status"] == final["status"]
    assert all("result" not in e for e in events)
    assert client.get("/v1/jobs/" + str(uuid.uuid4()), headers=headers).json()["code"] == "not_found"


def test_tools_inventory_does_not_execute_by_default(
    env: tuple[TestClient, dict[str, str], Path], tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    client, headers, _ = env
    bindir = tmp_path / "bin"
    bindir.mkdir()
    marker = tmp_path / "ran"
    fake = bindir / ("bandit.bat" if sys.platform == "win32" else "bandit")
    if sys.platform == "win32":
        fake.write_text(f'@echo off\r\necho ran> "{marker}"\r\necho bandit 9.9.9\r\n')
    else:
        fake.write_text(f"#!/bin/sh\necho ran > '{marker}'\necho 'bandit 9.9.9'\n")
        fake.chmod(fake.stat().st_mode | stat.S_IEXEC)
    monkeypatch.setenv("PATH", str(bindir))
    if sys.platform == "win32":
        monkeypatch.setenv("PATHEXT", ".BAT;.EXE")
    body = client.get("/v1/tools", headers=headers).json()
    assert not list(validator("toolInventory").iter_errors(body))
    bandit = next(t for t in body["tools"] if t["id"] == "bandit")
    assert bandit["installed"] and bandit["version"] is None and not marker.exists()
    probed = client.get("/v1/tools?probe_versions=true", headers=headers).json()
    bandit = next(t for t in probed["tools"] if t["id"] == "bandit")
    assert bandit["version"] == "9.9.9" and marker.exists()
    zap = next(t for t in probed["tools"] if t["id"] == "zap")
    assert zap["version_probed"] is False
    assert body["orchestration"] in ("not_available", "managed")
    assert all(not t["installed"] for t in body["managed"])
    shutil.rmtree(bindir)


def test_new_formats_require_contract_1_3(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, _ = env
    body = {
        "contract": "1.2",
        "job_id": "0193e7a2-5b1c-7c3d-8e4f-0a1b2c3d4e71",
        "kind": "import.parse",
        "payload": {
            "source_path": "imports/x",
            "sha256": "a" * 64,
            "expected_format": "grype-json",
            "limits": LIMITS,
        },
    }
    res = client.post("/v1/jobs", json=body, headers=headers)
    assert res.status_code == 400 and res.json()["code"] == "contract_unsupported"
    body["payload"]["expected_format"] = "not-a-format"  # type: ignore[index]
    body["contract"] = "1.3"
    res = client.post("/v1/jobs", json=body, headers=headers)
    assert res.status_code == 400 and res.json()["code"] == "validation_failed"
