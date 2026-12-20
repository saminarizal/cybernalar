"""Penyedia model pengganti untuk tes (httpx.MockTransport). Hanya dipakai di tes; tidak ada di aplikasi."""

from __future__ import annotations

import json
from collections.abc import Callable
from typing import Any

import httpx

from app.ai.providers import ProviderConfig, make_provider


class FakeModel:
    """Meniru /api/tags, /api/chat, /api/embed Ollama dan /models, /chat/completions OpenAI-compatible."""

    def __init__(
        self, replies: list[dict[str, Any] | str], *, reject_json_schema: bool = False, status: int = 200
    ) -> None:
        self.replies = list(replies)
        self.requests: list[dict[str, Any]] = []
        self.reject_json_schema = reject_json_schema
        self.status = status

    def handler(self, request: httpx.Request) -> httpx.Response:
        body = json.loads(request.content) if request.content else {}
        self.requests.append({"path": request.url.path, "body": body, "headers": dict(request.headers)})
        if self.status != 200:
            return httpx.Response(self.status, json={"error": "x"})
        path = request.url.path
        if path.endswith("/api/tags"):
            return httpx.Response(
                200,
                json={
                    "models": [
                        {
                            "name": "qwen2.5:3b",
                            "size": 1900000000,
                            "digest": "abc",
                            "details": {
                                "family": "qwen2",
                                "parameter_size": "3.1B",
                                "quantization_level": "Q4_K_M",
                            },
                        },
                        {"name": "nomic-embed-text:latest"},
                    ]
                },
            )
        if path.endswith("/api/ps"):
            return httpx.Response(
                200, json={"models": [{"name": "qwen2.5:3b", "size": 2600000000, "size_vram": 0}]}
            )
        if path.endswith("/models"):
            return httpx.Response(200, json={"data": [{"id": "CiteNalar"}]})
        if path.endswith("/api/embed") or path.endswith("/embeddings"):
            texts = body["input"]
            vecs = [bag_vector(t) for t in texts]
            if path.endswith("/embeddings"):
                return httpx.Response(
                    200, json={"data": [{"index": i, "embedding": v} for i, v in enumerate(vecs)]}
                )
            return httpx.Response(200, json={"embeddings": vecs})
        if (
            path.endswith("/chat/completions")
            and self.reject_json_schema
            and body["response_format"]["type"] == "json_schema"
        ):
            return httpx.Response(400, json={"error": "response_format not supported"})
        reply = self.replies.pop(0) if self.replies else "{}"
        content = reply if isinstance(reply, str) else json.dumps(reply)
        if path.endswith("/api/chat"):
            return httpx.Response(
                200,
                json={
                    "model": body["model"],
                    "message": {"role": "assistant", "content": content},
                    "prompt_eval_count": 900,
                    "eval_count": 120,
                    "total_duration": 9_000_000_000,
                    "load_duration": 1_000_000_000,
                    "prompt_eval_duration": 5_000_000_000,
                    "eval_duration": 3_000_000_000,
                },
            )
        if path.endswith("/chat/completions"):
            if self.reject_json_schema and body["response_format"]["type"] == "json_schema":
                return httpx.Response(400, json={"error": "response_format not supported"})
            return httpx.Response(
                200,
                json={
                    "model": body["model"],
                    "choices": [{"message": {"content": content}}],
                    "usage": {"prompt_tokens": 800, "completion_tokens": 100},
                },
            )
        return httpx.Response(404)

    def provider(
        self,
        kind: str = "ollama",
        base_url: str = "http://127.0.0.1:11434",
        model: str = "qwen2.5:3b",
        credential: str | None = None,
        embed_model: str | None = None,
    ) -> Any:
        cfg = ProviderConfig(kind, base_url, model, 30.0, credential, embed_model)  # type: ignore[arg-type]
        return make_provider(cfg, httpx.MockTransport(self.handler))


VOCAB = [
    "sql",
    "query",
    "inject",
    "command",
    "shell",
    "subprocess",
    "pickle",
    "deserial",
    "random",
    "hash",
    "md5",
    "xml",
    "entity",
    "path",
    "file",
    "cookie",
    "secure",
    "redirect",
    "html",
    "script",
]


def bag_vector(text: str) -> list[float]:
    t = text.lower()
    return [float(t.count(w)) for w in VOCAB] + [0.01]


def embedder(texts: list[str]) -> list[list[float]]:
    return [bag_vector(t) for t in texts]


Handler = Callable[[httpx.Request], httpx.Response]
