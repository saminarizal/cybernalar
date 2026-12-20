from __future__ import annotations

from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from app.application import create_app
from app.config.settings import EngineSettings
from app.core.security import LocalAuthMiddleware, new_session_token

HOST = "127.0.0.1:50000"


@pytest.fixture
def client_and_token(tmp_path: Path) -> tuple[TestClient, str]:
    token = new_session_token()
    app = create_app(EngineSettings(data_dir=tmp_path), token, allowed_hosts=[HOST])
    return TestClient(app, base_url=f"http://{HOST}"), token


def auth(token: str) -> dict[str, str]:
    return {"Authorization": f"Bearer {token}"}


def test_token_is_long_and_unique() -> None:
    tokens = {new_session_token() for _ in range(100)}
    assert len(tokens) == 100
    assert all(len(t) >= 43 for t in tokens)  # 32 byte base64url


def test_short_token_refused_by_middleware() -> None:
    with pytest.raises(ValueError):
        LocalAuthMiddleware(app=lambda *_: None, token="short", allowed_hosts=[HOST])  # type: ignore[arg-type]


def test_missing_token_rejected(client_and_token: tuple[TestClient, str]) -> None:
    client, _ = client_and_token
    r = client.get("/v1/health")
    assert r.status_code == 401
    assert r.json()["error"]["code"] == "UNAUTHORIZED"


def test_wrong_token_rejected(client_and_token: tuple[TestClient, str]) -> None:
    client, _ = client_and_token
    assert client.get("/v1/health", headers=auth("x" * 43)).status_code == 401


def test_non_bearer_scheme_rejected(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    assert client.get("/v1/health", headers={"Authorization": f"Basic {token}"}).status_code == 401


def test_foreign_host_rejected_even_with_token(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    r = client.get("/v1/health", headers={**auth(token), "Host": "evil.example:50000"})
    assert r.status_code == 421
    assert r.json()["error"]["code"] == "FORBIDDEN_HOST"


def test_localhost_name_is_not_accepted(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    assert client.get("/v1/health", headers={**auth(token), "Host": "localhost:50000"}).status_code == 421


def test_valid_token_ok(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    r = client.get("/v1/health", headers=auth(token))
    assert r.status_code == 200
    body = r.json()
    assert body["status"] == "ok" and body["api"] == "v1" and body["plugin_api"] == 1


def test_openapi_docs_disabled(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    for path in ("/docs", "/openapi.json", "/redoc"):
        assert client.get(path, headers=auth(token)).status_code == 404


def test_hardware_and_process_endpoints(client_and_token: tuple[TestClient, str]) -> None:
    client, token = client_and_token
    hw = client.get("/v1/system/hardware", headers=auth(token)).json()
    assert hw["ram_total_mb"] > 0 and hw["os"]
    first = client.get("/v1/system/process", headers=auth(token)).json()
    assert first["rss_mb"] > 0 and first["threads"] >= 1
