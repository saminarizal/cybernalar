"""API AI kontrak 1.2: penyedia, basis pengetahuan, prioritas, dan job analisis (keluaran divalidasi ke skema)."""

from __future__ import annotations

import time
import uuid
from collections.abc import Iterator
from pathlib import Path
from typing import Any

import pytest
from fastapi.testclient import TestClient

from app.application import create_app
from app.config.settings import EngineSettings
from app.core.security import new_session_token
from app.jobs import ai_jobs
from tests.ai_fakes import FakeModel
from tests.test_ai_analysis import GOOD
from tests.test_jobs_api import validator

HOST = "127.0.0.1:50003"
OLLAMA = {"kind": "ollama", "base_url": "http://127.0.0.1:11434", "model": "qwen2.5:3b"}


@pytest.fixture
def env(tmp_path: Path) -> Iterator[tuple[TestClient, dict[str, str], Path]]:
    token = new_session_token()
    ws = tmp_path / "workspace"
    (ws / "files").mkdir(parents=True)
    app = create_app(EngineSettings(data_dir=tmp_path / "data"), token, [HOST])
    with TestClient(app, base_url=f"http://{HOST}") as client:
        headers = {"Authorization": f"Bearer {token}"}
        client.put("/v1/workspace", headers=headers, json={"root": str(ws)})
        yield client, headers, ws


def wait(client: TestClient, headers: dict[str, str], job_id: str) -> dict[str, Any]:
    for _ in range(200):
        snap: dict[str, Any] = client.get(f"/v1/jobs/{job_id}", headers=headers).json()
        if snap["status"] in ("succeeded", "failed", "cancelled"):
            return snap
        time.sleep(0.02)
    raise AssertionError("job tidak selesai")


def job(kind: str, payload: dict[str, Any], contract: str = "1.2") -> dict[str, Any]:
    return {"contract": contract, "job_id": str(uuid.uuid4()), "kind": kind, "payload": payload}


def test_prioritize_endpoint(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, _ = env
    body = {
        "findings": [
            {"finding_id": "a", "reported_severity": "high", "tool_confidence": "high"},
            {"finding_id": "b", "reported_severity": "low", "kev": True},
        ],
        "method": "topsis",
        "weighting": "entropy",
        "with_sensitivity": True,
    }
    res = client.post("/v1/prioritize", headers=headers, json=body)
    assert res.status_code == 200
    data = res.json()
    assert len(data["items"]) == 2 and data["criteria_definitions"][0]["id"] == "technical_severity"
    validator("prioritizationResult").validate(data)
    bad = client.post("/v1/prioritize", headers=headers, json={"findings": [], "method": "topsis"})
    assert bad.status_code == 400 and bad.json()["code"] == "validation_failed"


def test_kb_jobs_catalog_and_search(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, ws = env
    (ws / "files" / "kb").mkdir()
    (ws / "files" / "kb" / "note.md").write_text(
        "# Catatan Uji\n\nGunakan parameterized query untuk SQL injection."
    )
    payload = {
        "source_id": "user-document",
        "path": "files/kb/note.md",
        "user_meta": {"title": "Catatan Uji", "license": "CC BY 4.0"},
    }
    assert (
        client.post("/v1/jobs", headers=headers, json=job("kb.ingest", payload, "1.1")).json()["code"]
        == "contract_unsupported"
    )
    req = job("kb.ingest", payload)
    assert client.post("/v1/jobs", headers=headers, json=req).status_code == 202
    snap = wait(client, headers, req["job_id"])
    assert snap["status"] == "succeeded" and snap["result"]["snapshot"]["doc_count"] == 1
    escape = job("kb.ingest", {"source_id": "mitre-cwe", "path": "../x.xml"})
    client.post("/v1/jobs", headers=headers, json=escape)
    assert wait(client, headers, escape["job_id"])["error"]["code"] == "path_outside_workspace"
    offline = job("kb.ingest", {"source_id": "mitre-cwe"})
    client.post("/v1/jobs", headers=headers, json=offline)
    assert wait(client, headers, offline["job_id"])["error"]["code"] == "validation_failed"
    idx = job("kb.index", {})
    client.post("/v1/jobs", headers=headers, json=idx)
    assert wait(client, headers, idx["job_id"])["result"]["index"]["modes"] == ["bm25"]
    cat = client.get("/v1/kb", headers=headers).json()
    assert {s["source_id"] for s in cat["registry"]} >= {"mitre-cwe", "owasp-cheatsheets", "cve"}
    hits = client.post(
        "/v1/kb/search", headers=headers, json={"query": "sql injection", "mode": "bm25"}
    ).json()["hits"]
    assert hits[0]["source_id"] == "user-catatan-uji" and hits[0]["license"] == "CC BY 4.0"
    dense = client.post("/v1/kb/search", headers=headers, json={"query": "sql", "mode": "dense"})
    assert dense.status_code == 409 and dense.json()["code"] == "model_unavailable"


def test_finding_analysis_job(
    env: tuple[TestClient, dict[str, str], Path], monkeypatch: pytest.MonkeyPatch
) -> None:
    client, headers, _ = env
    fake = FakeModel([GOOD, GOOD])
    monkeypatch.setattr(
        ai_jobs, "make_provider", lambda cfg: fake.provider(cfg.kind, cfg.base_url, cfg.model, cfg.credential)
    )
    finding = {
        "finding_id": "f-1",
        "title": "SQL injection",
        "cwe_ids": [89],
        "reported_severity": "high",
        "evidence": [
            {"kind": "scanner_result", "source": "bandit B608", "text": "Possible SQL injection."},
            {"kind": "code_snippet", "source": "a.py:3", "text": "cur.execute('...' % uid)"},
        ],
    }
    req = job(
        "ai.finding_analysis",
        {
            "provider": OLLAMA,
            "findings": [finding, {**finding, "finding_id": "f-2"}],
            "retrieval": {"enabled": False},
        },
    )
    assert client.post("/v1/jobs", headers=headers, json=req).status_code == 202
    snap = wait(client, headers, req["job_id"])
    assert snap["status"] == "succeeded" and snap["progress"] == {"done": 2, "total": 2}
    for rec in snap["result"]["analyses"]:
        validator("aiAnalysisRecord").validate(rec)
        assert (
            "validation_status" not in rec
            and rec["output"]["assessment"]["hypothesis"] == "likely_true_positive"
        )
    # Penyedia jarak jauh tanpa persetujuan: job gagal dengan consent_required, tanpa memanggil model.
    before = len(fake.requests)
    remote = job(
        "ai.finding_analysis",
        {
            "provider": {**OLLAMA, "kind": "9router", "base_url": "http://127.0.0.1:20128/v1"},
            "findings": [finding],
            "retrieval": {"enabled": False},
        },
    )
    client.post("/v1/jobs", headers={**headers, "X-CN-Provider-Credential": "secret-key"}, json=remote)
    snap = wait(client, headers, remote["job_id"])
    assert snap["error"]["code"] == "consent_required" and len(fake.requests) == before
    assert "secret-key" not in str(snap)
    invalid = job("ai.finding_analysis", {"provider": OLLAMA, "findings": [{**finding, "evidence": []}]})
    assert client.post("/v1/jobs", headers=headers, json=invalid).status_code == 400


def test_retired_job_kinds_report_not_implemented(env: tuple[TestClient, dict[str, str], Path]) -> None:
    client, headers, _ = env
    res = client.post("/v1/jobs", headers=headers, json=job("ai.analyze", {}))
    assert res.status_code == 501 and res.json()["code"] == "not_implemented"
