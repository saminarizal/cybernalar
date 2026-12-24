"""Penyedia model: Ollama (lokal, default), API OpenAI-compatible, dan 9Router (opt-in, jarak jauh).

Aturan lokalitas (ADR-0013): hanya Ollama di alamat loopback dengan nama model bukan `*-cloud`/`*:cloud`
yang dianggap lokal. Semua yang lain dianggap jarak jauh walau host-nya di LAN, karena tujuan akhir data
tidak dapat dipastikan. Kredensial tidak pernah dicatat; ia diterima per permintaan dan hanya dipakai
sebagai header HTTP.
"""

from __future__ import annotations

import ipaddress
import time
from dataclasses import asdict, dataclass, field
from typing import Any, Literal, Protocol
from urllib.parse import urlsplit

import httpx

from app.core.problems import ProblemCode, ProblemError

ProviderKind = Literal["ollama", "openai_compatible", "9router"]
Locality = Literal["local", "remote"]

DEFAULT_BASE_URL: dict[str, str] = {
    "ollama": "http://127.0.0.1:11434",
    "9router": "http://127.0.0.1:20128/v1",
    "openai_compatible": "",
}
MAX_RESPONSE_BYTES = 2 * 1024 * 1024


@dataclass(frozen=True, slots=True)
class ProviderConfig:
    kind: ProviderKind
    base_url: str
    model: str
    timeout_s: float = 120.0
    credential: str | None = field(default=None, repr=False)
    embed_model: str | None = None
    # Ollama: jendela konteks eksplisit; default runtime bisa lebih kecil dan memotong prompt RAG diam-diam.
    context_length: int = 8192
    # Model "thinking" (mis. qwen3): False mematikan penalaran panjang; None = perilaku bawaan model.
    think: bool | None = None

    @property
    def locality(self) -> Locality:
        return classify_locality(self.kind, self.base_url, self.model)


def classify_locality(kind: str, base_url: str, model: str) -> Locality:
    if kind != "ollama":
        return "remote"
    if model.endswith("-cloud") or model.endswith(":cloud"):
        return "remote"
    host = urlsplit(base_url).hostname or ""
    if host == "localhost":
        return "local"
    try:
        return "local" if ipaddress.ip_address(host).is_loopback else "remote"
    except ValueError:
        return "remote"


@dataclass(slots=True)
class Usage:
    prompt_tokens: int | None = None
    output_tokens: int | None = None
    total_ms: float | None = None
    load_ms: float | None = None
    prompt_eval_ms: float | None = None
    eval_ms: float | None = None

    @property
    def output_tokens_per_s(self) -> float | None:
        if self.output_tokens and self.eval_ms:
            return round(self.output_tokens / (self.eval_ms / 1000), 2)
        return None

    def as_dict(self) -> dict[str, Any]:
        return {
            "prompt_tokens": self.prompt_tokens,
            "output_tokens": self.output_tokens,
            "total_ms": self.total_ms,
            "load_ms": self.load_ms,
            "prompt_eval_ms": self.prompt_eval_ms,
            "eval_ms": self.eval_ms,
            "output_tokens_per_s": self.output_tokens_per_s,
        }


@dataclass(slots=True)
class ChatResult:
    content: str
    model: str
    usage: Usage
    structured: Literal["json_schema", "json_object", "none"]


@dataclass(slots=True)
class ModelInfo:
    name: str
    size_bytes: int | None = None
    digest: str | None = None
    family: str | None = None
    parameter_size: str | None = None
    quantization: str | None = None


class Provider(Protocol):
    config: ProviderConfig

    def list_models(self) -> list[ModelInfo]: ...
    def chat(
        self, messages: list[dict[str, str]], schema: dict[str, Any], *, seed: int, temperature: float
    ) -> ChatResult: ...
    def embed(self, texts: list[str]) -> list[list[float]]: ...
    def running(self) -> list[dict[str, Any]]: ...


def _fail(code: ProblemCode, status: int, detail: str, retriable: bool | None = None) -> ProblemError:
    return ProblemError(code, status, detail[:500], retriable=retriable)


class _HttpProvider:
    def __init__(self, config: ProviderConfig, transport: httpx.BaseTransport | None = None) -> None:
        if not config.base_url.startswith(("http://", "https://")):
            raise _fail(ProblemCode.VALIDATION_FAILED, 400, "base_url must be http(s)://")
        self.config = config
        headers = {"Accept": "application/json"}
        if config.credential:
            headers["Authorization"] = f"Bearer {config.credential}"
        # trust_env=False: proksi sistem tidak boleh diam-diam mengalihkan lalu lintas model lokal.
        self._client = httpx.Client(
            base_url=config.base_url.rstrip("/"),
            headers=headers,
            timeout=httpx.Timeout(config.timeout_s, connect=min(10.0, config.timeout_s)),
            transport=transport,
            trust_env=False,
            follow_redirects=False,
        )

    def close(self) -> None:
        self._client.close()

    def _request(self, method: str, path: str, body: dict[str, Any] | None = None) -> Any:
        try:
            resp = self._client.request(method, path, json=body)
        except httpx.TimeoutException as exc:
            raise _fail(
                ProblemCode.TIMEOUT,
                504,
                f"The model did not respond within {self.config.timeout_s:.0f} seconds.",
            ) from exc
        except httpx.HTTPError as exc:
            # Koneksi ditolak/putus bersifat sementara: dapat dicoba ulang (DEF-QA-01).
            raise _fail(
                ProblemCode.MODEL_UNAVAILABLE,
                503,
                f"Cannot connect to the provider: {type(exc).__name__}.",
                retriable=True,
            ) from exc
        if len(resp.content) > MAX_RESPONSE_BYTES:
            raise _fail(ProblemCode.VALIDATION_FAILED, 502, "The provider response exceeds the size limit.")
        if resp.status_code in (401, 403):
            raise _fail(
                ProblemCode.MODEL_UNAVAILABLE, 503, "The provider rejected the credentials.", retriable=False
            )
        if resp.status_code == 404:
            raise _fail(
                ProblemCode.MODEL_UNAVAILABLE,
                503,
                "Endpoint or model not found at the provider.",
                retriable=False,
            )
        if resp.status_code >= 400:
            # 429 dan 5xx biasanya sementara; 4xx lain (kredensial, model tidak ada, permintaan salah) tidak.
            transient = resp.status_code == 429 or resp.status_code >= 500
            raise _fail(
                ProblemCode.MODEL_UNAVAILABLE,
                503,
                f"The provider returned HTTP {resp.status_code}.",
                retriable=transient,
            )
        try:
            return resp.json()
        except ValueError as exc:
            raise _fail(ProblemCode.VALIDATION_FAILED, 502, "The provider response is not JSON.") from exc


class OllamaProvider(_HttpProvider):
    """API native Ollama: /api/tags, /api/ps, /api/chat (format = JSON schema), /api/embed."""

    def list_models(self) -> list[ModelInfo]:
        data = self._request("GET", "/api/tags")
        out = []
        for m in data.get("models", []) if isinstance(data, dict) else []:
            details = m.get("details") or {}
            out.append(
                ModelInfo(
                    name=str(m.get("name", "")),
                    size_bytes=m.get("size"),
                    digest=m.get("digest"),
                    family=details.get("family"),
                    parameter_size=details.get("parameter_size"),
                    quantization=details.get("quantization_level"),
                )
            )
        return out

    def running(self) -> list[dict[str, Any]]:
        data = self._request("GET", "/api/ps")
        return [
            {
                "name": m.get("name"),
                "size": m.get("size"),
                "size_vram": m.get("size_vram"),
                "context_length": m.get("context_length"),
            }
            for m in (data.get("models", []) if isinstance(data, dict) else [])
        ]

    def chat(
        self, messages: list[dict[str, str]], schema: dict[str, Any], *, seed: int, temperature: float
    ) -> ChatResult:
        started = time.monotonic()
        data = self._request(
            "POST",
            "/api/chat",
            {
                "model": self.config.model,
                "messages": messages,
                "stream": False,
                "format": schema,
                "options": {"temperature": temperature, "seed": seed, "num_ctx": self.config.context_length},
                **({"think": self.config.think} if self.config.think is not None else {}),
            },
        )
        if not isinstance(data, dict) or not isinstance(data.get("message"), dict):
            raise _fail(ProblemCode.VALIDATION_FAILED, 502, "The /api/chat response has an unexpected shape.")
        ns = 1_000_000.0
        usage = Usage(
            prompt_tokens=data.get("prompt_eval_count"),
            output_tokens=data.get("eval_count"),
            total_ms=(data["total_duration"] / ns)
            if data.get("total_duration")
            else round((time.monotonic() - started) * 1000, 1),
            load_ms=(data["load_duration"] / ns) if data.get("load_duration") else None,
            prompt_eval_ms=(data["prompt_eval_duration"] / ns) if data.get("prompt_eval_duration") else None,
            eval_ms=(data["eval_duration"] / ns) if data.get("eval_duration") else None,
        )
        return ChatResult(
            str(data["message"].get("content", "")),
            str(data.get("model", self.config.model)),
            usage,
            "json_schema",
        )

    def embed(self, texts: list[str]) -> list[list[float]]:
        model = self.config.embed_model or self.config.model
        data = self._request("POST", "/api/embed", {"model": model, "input": texts})
        vectors = data.get("embeddings") if isinstance(data, dict) else None
        if not isinstance(vectors, list) or len(vectors) != len(texts):
            raise _fail(
                ProblemCode.VALIDATION_FAILED,
                502,
                "The /api/embed response does not match the number of inputs.",
            )
        return [[float(x) for x in v] for v in vectors]


class OpenAICompatibleProvider(_HttpProvider):
    """/models, /chat/completions (response_format json_schema, mundur ke json_object), /embeddings.

    Dipakai juga untuk 9Router, yang mengekspos API OpenAI-compatible (ADR-0013)."""

    def list_models(self) -> list[ModelInfo]:
        data = self._request("GET", "/models")
        items = data.get("data", []) if isinstance(data, dict) else []
        return [ModelInfo(name=str(m.get("id", ""))) for m in items if isinstance(m, dict)]

    def running(self) -> list[dict[str, Any]]:
        return []

    def chat(
        self, messages: list[dict[str, str]], schema: dict[str, Any], *, seed: int, temperature: float
    ) -> ChatResult:
        started = time.monotonic()
        body: dict[str, Any] = {
            "model": self.config.model,
            "messages": messages,
            "temperature": temperature,
            "seed": seed,
            "response_format": {
                "type": "json_schema",
                "json_schema": {"name": "analysis", "schema": schema, "strict": False},
            },
        }
        mode: Literal["json_schema", "json_object"] = "json_schema"
        try:
            data = self._request("POST", "/chat/completions", body)
        except ProblemError as exc:
            # Sebagian gateway belum mendukung json_schema; coba json_object, skema tetap divalidasi engine.
            if exc.status != 503 or "HTTP 400" not in (exc.detail or ""):
                raise
            body["response_format"] = {"type": "json_object"}
            mode = "json_object"
            data = self._request("POST", "/chat/completions", body)
        try:
            content = data["choices"][0]["message"]["content"]
        except (KeyError, IndexError, TypeError) as exc:
            raise _fail(
                ProblemCode.VALIDATION_FAILED, 502, "The chat/completions response has an unexpected shape."
            ) from exc
        u = data.get("usage") or {}
        usage = Usage(
            prompt_tokens=u.get("prompt_tokens"),
            output_tokens=u.get("completion_tokens"),
            total_ms=round((time.monotonic() - started) * 1000, 1),
        )
        return ChatResult(str(content or ""), str(data.get("model", self.config.model)), usage, mode)

    def embed(self, texts: list[str]) -> list[list[float]]:
        data = self._request(
            "POST", "/embeddings", {"model": self.config.embed_model or self.config.model, "input": texts}
        )
        items = data.get("data") if isinstance(data, dict) else None
        if not isinstance(items, list) or len(items) != len(texts):
            raise _fail(
                ProblemCode.VALIDATION_FAILED,
                502,
                "The /embeddings response does not match the number of inputs.",
            )
        ordered = sorted(items, key=lambda d: d.get("index", 0))
        return [[float(x) for x in d["embedding"]] for d in ordered]


def make_provider(
    config: ProviderConfig, transport: httpx.BaseTransport | None = None
) -> OllamaProvider | OpenAICompatibleProvider:
    if config.kind == "ollama":
        return OllamaProvider(config, transport)
    return OpenAICompatibleProvider(config, transport)


def test_connection(provider: OllamaProvider | OpenAICompatibleProvider) -> dict[str, Any]:
    """Uji koneksi: daftar model + memastikan model terpilih tersedia. Tidak mengirim data temuan."""
    started = time.monotonic()
    models = provider.list_models()
    names = {m.name for m in models}
    wanted = provider.config.model
    available = wanted in names or (provider.config.kind == "ollama" and f"{wanted}:latest" in names)
    embed_ok = None
    if provider.config.embed_model:
        embed_ok = provider.config.embed_model in names or f"{provider.config.embed_model}:latest" in names
    return {
        "reachable": True,
        "latency_ms": round((time.monotonic() - started) * 1000, 1),
        "locality": provider.config.locality,
        "model_available": available,
        "embed_model_available": embed_ok,
        "models": [asdict(m) for m in models],
    }
