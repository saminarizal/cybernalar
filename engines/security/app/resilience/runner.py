"""Uji ketahanan: uji beban HTTP bertahap, berbatas, dengan circuit breaker wajib (ADR-0026).

Modul ini MENGUKUR dan BERHENTI di titik tekanan; ia tidak pernah mempertahankan kondisi
tak-berfungsi. Tidak ada mode flood volumetrik, amplifikasi, spoofing, paket mentah, atau
koordinasi terdistribusi. Semua permintaan sah, dari satu asal, di layer HTTP, ke satu URL
dalam cakupan yang diotorisasi. Caps, durasi, dan circuit breaker bersifat keras dan tidak
dapat dilepas dari pemanggil.
"""

from __future__ import annotations

import asyncio
import contextlib
import hashlib
import json
import time
import urllib.parse
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

import httpx

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.jobs.store import JobContext
from app.scans.runner import _valid_host  # validasi host yang sama dengan pemindaian

# Batas keras: tidak dapat dilampaui dari UI atau API (ADR-0026 butir 5).
MAX_RPS = 200
MAX_CONCURRENCY = 200
MAX_DURATION_S = 900
MAX_SLOW_CONN = 100
MAX_SLOW_HOLD_S = 30
REQUEST_TIMEOUT_S = 10.0
BASELINE_SAMPLES = 10
# Circuit breaker: berhenti saat tekanan nyata. Bawaan konservatif.
DEFAULT_ERROR_BREAKER = 0.5
DEFAULT_LATENCY_BREAKER = 5.0
EXPECTED_FORMAT = "resilience-json"


@dataclass(slots=True)
class ResilienceRequest:
    target_url: str
    allowed_hosts: tuple[str, ...]
    allow_target_network: bool
    output_dir: str
    start_rps: int
    step_rps: int
    step_seconds: int
    max_rps: int
    max_concurrency: int
    duration_s: int
    error_breaker: float
    latency_breaker: float
    connection_probe: bool
    max_slow_conn: int
    slow_hold_s: int
    timeout_s: int


def _clamp(value: int, low: int, high: int) -> int:
    return max(low, min(int(value), high))


def parse_request(payload: dict[str, Any]) -> ResilienceRequest:
    target = payload["target"]
    network = payload.get("network", {})
    limits = payload.get("limits", {})
    breaker = payload.get("breaker", {})
    probe = payload.get("connection_probe", {})
    max_rps = _clamp(limits.get("max_rps", 50), 1, MAX_RPS)
    return ResilienceRequest(
        target_url=str(target["url"]),
        allowed_hosts=tuple(h.lower().rstrip(".") for h in payload.get("allowed_hosts", [])),
        allow_target_network=bool(network.get("target", False)),
        output_dir=str(payload["output_dir"]),
        start_rps=_clamp(limits.get("start_rps", 5), 1, max_rps),
        step_rps=_clamp(limits.get("step_rps", 10), 1, MAX_RPS),
        step_seconds=_clamp(limits.get("step_seconds", 10), 1, 120),
        max_rps=max_rps,
        max_concurrency=_clamp(limits.get("max_concurrency", 50), 1, MAX_CONCURRENCY),
        duration_s=_clamp(limits.get("duration_s", 120), 1, MAX_DURATION_S),
        # Circuit breaker tidak dapat dimatikan: nilai hanya boleh lebih ketat dari default,
        # tidak pernah dilonggarkan tanpa batas.
        error_breaker=min(float(breaker.get("error_rate", DEFAULT_ERROR_BREAKER)), DEFAULT_ERROR_BREAKER),
        latency_breaker=min(
            float(breaker.get("latency_multiple", DEFAULT_LATENCY_BREAKER)), DEFAULT_LATENCY_BREAKER
        ),
        connection_probe=bool(probe.get("enabled", True)),
        max_slow_conn=_clamp(probe.get("max_connections", 50), 1, MAX_SLOW_CONN),
        slow_hold_s=_clamp(probe.get("hold_s", 10), 1, MAX_SLOW_HOLD_S),
        timeout_s=_clamp(limits.get("timeout_s", 1200), 1, MAX_DURATION_S + 300),
    )


def check_target(req: ResilienceRequest) -> str:
    """Gerbang target web: URL sah, host dalam cakupan, dan izin jaringan proyek. Mengembalikan host."""
    parsed = urllib.parse.urlsplit(req.target_url)
    host = (parsed.hostname or "").lower().rstrip(".")
    if parsed.scheme not in ("http", "https") or not host or parsed.username or parsed.password:
        raise ProblemError(
            ProblemCode.VALIDATION_FAILED, 400, "Target URL must be http(s) without credentials."
        )
    if not req.allowed_hosts or host not in req.allowed_hosts:
        raise ProblemError(
            ProblemCode.VALIDATION_FAILED, 403, f"Host {host} is not in this assessment's authorized scope."
        )
    for allowed in req.allowed_hosts:
        if not _valid_host(allowed):
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, f"Invalid allowed host: {allowed}.")
    if not req.allow_target_network:
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED,
            403,
            "Resilience testing generates real load; turn on this project's permission "
            "for authorized targets first.",
        )
    return host


# ---------------------------------------------------------------------- measurement


@dataclass(slots=True)
class StepResult:
    target_rps: int
    sent: int = 0
    completed: int = 0
    errors: int = 0
    http_429: int = 0
    http_5xx: int = 0
    latencies_ms: list[float] = field(default_factory=list)
    wall_s: float = 0.0

    @property
    def error_rate(self) -> float:
        return self.errors / self.sent if self.sent else 0.0

    def pct(self, q: float) -> float:
        if not self.latencies_ms:
            return 0.0
        data = sorted(self.latencies_ms)
        idx = min(len(data) - 1, int(q * len(data)))
        return round(data[idx], 1)

    def to_json(self) -> dict[str, Any]:
        return {
            "target_rps": self.target_rps,
            "sent": self.sent,
            "completed": self.completed,
            "errors": self.errors,
            "http_429": self.http_429,
            "http_5xx": self.http_5xx,
            "achieved_rps": round(self.completed / self.wall_s, 1) if self.wall_s > 0 else 0.0,
            "error_rate": round(self.error_rate, 3),
            "latency_p50_ms": self.pct(0.50),
            "latency_p95_ms": self.pct(0.95),
            "latency_p99_ms": self.pct(0.99),
        }


async def _run_step(
    client: httpx.AsyncClient, url: str, req: ResilienceRequest, target_rps: int, ctx: JobContext
) -> StepResult:
    step = StepResult(target_rps=target_rps)
    sem = asyncio.Semaphore(req.max_concurrency)
    interval = 1.0 / target_rps
    started = time.monotonic()
    deadline = started + req.step_seconds
    tasks: list[asyncio.Task[None]] = []

    async def one() -> None:
        async with sem:
            begin = time.monotonic()
            try:
                resp = await client.get(url)
                step.completed += 1
                step.latencies_ms.append((time.monotonic() - begin) * 1000.0)
                if resp.status_code == 429:
                    step.http_429 += 1
                elif resp.status_code >= 500:
                    step.http_5xx += 1
                    step.errors += 1
            except (httpx.HTTPError, OSError):
                step.errors += 1

    next_at = started
    while time.monotonic() < deadline:
        if ctx.cancel.cancelled:
            break
        step.sent += 1
        tasks.append(asyncio.create_task(one()))
        next_at += interval
        sleep_for = next_at - time.monotonic()
        if sleep_for > 0:
            await asyncio.sleep(sleep_for)
    if tasks:
        await asyncio.gather(*tasks, return_exceptions=True)
    step.wall_s = time.monotonic() - started
    return step


async def _baseline(client: httpx.AsyncClient, url: str) -> tuple[float, int, int]:
    latencies: list[float] = []
    ok = 0
    errors = 0
    for _ in range(BASELINE_SAMPLES):
        begin = time.monotonic()
        try:
            resp = await client.get(url)
            latencies.append((time.monotonic() - begin) * 1000.0)
            if resp.status_code < 500:
                ok += 1
            else:
                errors += 1
        except (httpx.HTTPError, OSError):
            errors += 1
        await asyncio.sleep(0.1)
    p95 = 0.0
    if latencies:
        data = sorted(latencies)
        p95 = round(data[min(len(data) - 1, int(0.95 * len(data)))], 1)
    return p95, ok, errors


async def _connection_probe(
    host: str, port: int, use_tls: bool, req: ResilienceRequest, ctx: JobContext
) -> dict[str, Any]:
    """Membuka koneksi lambat berbatas untuk memeriksa KEBERADAAN timeout dan batas koneksi server."""
    opened = 0
    refused = 0
    closed_early = 0
    writers: list[asyncio.StreamWriter] = []
    try:
        for _ in range(req.max_slow_conn):
            if ctx.cancel.cancelled:
                break
            try:
                _reader, writer = await asyncio.wait_for(
                    asyncio.open_connection(
                        host, port, ssl=use_tls, server_hostname=host if use_tls else None
                    ),
                    timeout=5.0,
                )
            except (OSError, TimeoutError):
                refused += 1
                continue
            opened += 1
            writer.write(b"GET / HTTP/1.1\r\nHost: " + host.encode("idna") + b"\r\n")
            with contextlib.suppress(OSError):
                await writer.drain()
            writers.append(writer)
        held = time.monotonic()
        deadline = held + req.slow_hold_s
        while time.monotonic() < deadline and not ctx.cancel.cancelled:
            await asyncio.sleep(0.5)
            for writer in writers:
                if writer.is_closing():
                    closed_early += 1
            closed_early = min(closed_early, opened)
            if closed_early >= opened:
                break
    finally:
        for writer in writers:
            with contextlib.suppress(OSError):
                writer.close()
    return {
        "opened": opened,
        "refused": refused,
        "server_closed_idle": closed_early >= max(1, opened),
        "held_s": req.slow_hold_s,
    }


def _findings(
    host: str,
    url: str,
    steps: list[StepResult],
    tripped_rps: int | None,
    breaker_reason: str | None,
    probe: dict[str, Any] | None,
) -> list[dict[str, Any]]:
    findings: list[dict[str, Any]] = []
    saw_429 = any(s.http_429 > 0 for s in steps)
    max_rps = max((s.target_rps for s in steps), default=0)
    if not saw_429:
        findings.append(
            {
                "id": "resilience.no_rate_limiting",
                "title": "No rate limiting detected",
                "severity": "medium",
                "message": f"The target never returned HTTP 429 up to {max_rps} requests/second "
                "from a single origin. "
                "Without rate limiting, a flood of requests can degrade or deny the service. "
                "Add per-client rate limiting (reverse proxy, WAF, or application middleware).",
            }
        )
    else:
        onset = next((s.target_rps for s in steps if s.http_429 > 0), None)
        findings.append(
            {
                "id": "resilience.rate_limiting_present",
                "title": "Rate limiting is active",
                "severity": "info",
                "message": f"The target began returning HTTP 429 at about {onset} requests/second, "
                "so request throttling is in place.",
            }
        )
    if tripped_rps is not None:
        findings.append(
            {
                "id": "resilience.capacity_degradation",
                "title": "Capacity degradation point measured",
                "severity": "low",
                "message": f"Service degraded at about {tripped_rps} requests/second "
                f"({breaker_reason}); the test stopped there "
                "to protect the target. Use this as the headroom baseline and re-test after tuning.",
            }
        )
    if probe is not None and probe["opened"] > 0 and not probe["server_closed_idle"]:
        findings.append(
            {
                "id": "resilience.no_idle_timeout",
                "title": "No idle-connection timeout detected",
                "severity": "low",
                "message": f"The server kept {probe['opened']} slow/idle connections open "
                f"for {probe['held_s']} seconds without "
                "closing them. Without an idle timeout, held connections can exhaust the connection pool. "
                "Set a request/header read timeout (e.g. server keep-alive and header timeouts).",
            }
        )
    for f in findings:
        f["web"] = {"url": url, "host": host}
    return findings


def run_resilience(
    ctx: JobContext, workspace: Workspace, payload: dict[str, Any]
) -> tuple[dict[str, Any], None]:
    req = parse_request(payload)
    host = check_target(req)
    out_dir = workspace.resolve(req.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    parsed = urllib.parse.urlsplit(req.target_url)
    use_tls = parsed.scheme == "https"
    port = parsed.port or (443 if use_tls else 80)

    started = time.monotonic()
    result = asyncio.run(_measure(req, host, port, use_tls, ctx, started))
    report = {
        "schema": 1,
        "target": {"url": req.target_url, "host": host},
        "baseline": result["baseline"],
        "steps": [s.to_json() for s in result["steps"]],
        "circuit_breaker": {
            "tripped": result["tripped_rps"] is not None,
            "at_rps": result["tripped_rps"],
            "reason": result["reason"],
        },
        "connection_probe": result["probe"],
        "findings": result["findings"],
        "limits": {
            "max_rps": req.max_rps,
            "max_concurrency": req.max_concurrency,
            "duration_s": req.duration_s,
        },
    }
    out_file = out_dir / "resilience.json"
    out_file.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
    duration = round(time.monotonic() - started, 1)
    if ctx.cancel.cancelled:
        raise ProblemError(ProblemCode.CANCELLED, 499, "Resilience test stopped by the user.")
    outputs = [
        {
            "path": workspace.relative(out_file),
            "sha256": _sha256(out_file),
            "size": out_file.stat().st_size,
            "expected_format": EXPECTED_FORMAT,
        }
    ]
    return {
        "tool": {"id": "resilience", "name": "Resilience tester", "version": "1.0", "sha256": ""},
        "exit_code": 0,
        "duration_s": duration,
        "outputs": outputs,
        "warnings": result["warnings"],
        "stderr_tail": "",
        "network": {"target_hosts": [host], "data_hosts": []},
    }, None


async def _measure(
    req: ResilienceRequest, host: str, port: int, use_tls: bool, ctx: JobContext, started: float
) -> dict[str, Any]:
    warnings: list[str] = []
    steps: list[StepResult] = []
    tripped_rps: int | None = None
    reason: str | None = None
    limits = httpx.Limits(max_connections=req.max_concurrency, max_keepalive_connections=req.max_concurrency)
    async with httpx.AsyncClient(
        timeout=REQUEST_TIMEOUT_S,
        limits=limits,
        follow_redirects=False,
        verify=False,  # noqa: S501 - target uji milik pengguna, sertifikat bisa self-signed
        headers={"User-Agent": "CyberNalar-resilience"},
    ) as client:
        ctx.stage("scanning")
        baseline_p95, base_ok, base_err = await _baseline(client, req.target_url)
        if base_ok == 0:
            warnings.append(
                "The target did not answer the baseline requests; load results may be unreliable."
            )
        target_rps = req.start_rps
        while target_rps <= req.max_rps:
            if ctx.cancel.cancelled or (time.monotonic() - started) > req.duration_s:
                break
            ctx.progress(target_rps, req.max_rps)
            step = await _run_step(client, req.target_url, req, target_rps, ctx)
            steps.append(step)
            p95 = step.pct(0.95)
            if step.error_rate > req.error_breaker:
                tripped_rps, reason = target_rps, f"error rate {round(step.error_rate * 100)}%"
                break
            if baseline_p95 > 0 and p95 > baseline_p95 * req.latency_breaker:
                tripped_rps, reason = (
                    target_rps,
                    f"p95 latency {p95:.0f} ms vs {baseline_p95:.0f} ms baseline",
                )
                break
            target_rps += req.step_rps

        probe: dict[str, Any] | None = None
        if req.connection_probe and not ctx.cancel.cancelled:
            ctx.stage("collecting")
            try:
                probe = await asyncio.wait_for(
                    _connection_probe(host, port, use_tls, req, ctx), timeout=req.slow_hold_s + 15
                )
            except (TimeoutError, OSError):
                warnings.append("The connection-timeout probe could not complete.")
    findings = _findings(host, req.target_url, steps, tripped_rps, reason, probe)
    return {
        "baseline": {"p95_ms": baseline_p95, "ok": base_ok, "errors": base_err},
        "steps": steps,
        "tripped_rps": tripped_rps,
        "reason": reason,
        "probe": probe,
        "findings": findings,
        "warnings": warnings,
    }


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


__all__ = ["EXPECTED_FORMAT", "ResilienceRequest", "check_target", "parse_request", "run_resilience"]
