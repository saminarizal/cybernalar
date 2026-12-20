"""Layanan analisis AI: penjelasan temuan, analisis bukti, hipotesis positif palsu, saran CWE, rujukan,
remediasi (finding_analysis), korelasi temuan (correlation_review), dan ringkasan asesmen
(assessment_summary).

Hasil setiap analisis adalah rekaman append-only berisi keluaran terstruktur, laporan grounding, rujukan yang
diberikan ke model beserta versi sumbernya, manifest bukti (hash, bukan isi), versi prompt, model, dan metrik
pemakaian. Rekaman ini tidak pernah mengubah status validasi temuan.
"""

from __future__ import annotations

import hashlib
import json
import re
import secrets
from collections.abc import Callable
from dataclasses import dataclass, field
from datetime import UTC, datetime
from typing import Any

from pydantic import ValidationError

from app import __version__
from app.ai.grounding import Grounder
from app.ai.privacy import RedactionProfile, redact
from app.ai.prompts import build
from app.ai.providers import OllamaProvider, OpenAICompatibleProvider
from app.ai.schemas import TASK_MODELS, FindingInput, inline_schema
from app.core.problems import ProblemCode, ProblemError
from app.kb.store import KnowledgeBase

LABEL = "Analisis AI: hipotesis dan narasi, bukan keputusan validasi"
MAX_CODE_CHARS = 6000
MAX_TEXT_CHARS = 3000
MAX_REF_CHARS = 1500

Provider = OllamaProvider | OpenAICompatibleProvider


@dataclass(slots=True)
class Options:
    use_retrieval: bool = True
    top_k: int = 4
    retrieval_mode: str = "hybrid"
    seed: int = 7
    temperature: float = 0.0
    repair_attempts: int = 1
    deterministic_nonce: bool = False
    consent: dict[str, Any] | None = None
    redaction_profile: RedactionProfile = "standard"
    sources: list[str] | None = None


@dataclass(slots=True)
class _Material:
    sections: list[tuple[str, str]] = field(default_factory=list)
    evidence: dict[str, str] = field(default_factory=dict)
    references: dict[str, str] = field(default_factory=dict)
    findings: dict[str, str] = field(default_factory=dict)
    manifest: list[dict[str, Any]] = field(default_factory=list)
    ref_records: list[dict[str, Any]] = field(default_factory=list)
    redactions: set[str] = field(default_factory=set)


def _now() -> str:
    return datetime.now(UTC).replace(microsecond=0).isoformat().replace("+00:00", "Z")


def _sha(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8", errors="replace")).hexdigest()


def _profile(provider: Provider, opts: Options) -> RedactionProfile:
    if provider.config.locality == "local":
        return "local"
    consent = opts.consent
    if not consent:
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED,
            403,
            "Penyedia jarak jauh membutuhkan persetujuan proyek yang masih berlaku (ADR-0013).",
        )
    expires = str(consent.get("expires_at", ""))
    if not expires or expires <= _now():
        raise ProblemError(
            ProblemCode.CONSENT_REQUIRED, 403, "Persetujuan pengiriman data sudah kedaluwarsa."
        )
    return opts.redaction_profile if opts.redaction_profile in ("standard", "strict") else "standard"


def _add_evidence(
    mat: _Material, finding: FindingInput, profile: RedactionProfile, start: int = 1, prefix: str = ""
) -> int:
    n = start
    for item in finding.evidence:
        eid = f"E{n}"
        limit = MAX_CODE_CHARS if item.kind == "code_snippet" else MAX_TEXT_CHARS
        red = redact(item.text[:limit], profile, is_code=item.kind == "code_snippet")
        mat.redactions |= red.applied
        mat.evidence[eid] = red.text
        label = f"{eid} {item.kind} {prefix}{item.source}".strip()
        mat.sections.append((label, red.text))
        mat.manifest.append(
            {
                "id": eid,
                "kind": item.kind,
                "source": item.source,
                "sha256": _sha(item.text),
                "chars_sent": len(red.text),
                "truncated": len(item.text) > limit,
                "redactions": sorted(red.applied),
            }
        )
        n += 1
    return n


def _header(f: FindingInput) -> str:
    cwes = ", ".join(f"CWE-{c}" for c in f.cwe_ids) or "not reported"
    return (
        f"Title: {f.title}\nCategory: {f.category}\nReported CWE: {cwes}\n"
        f"Reported severity: {f.reported_severity}\n"
        f"Tools: {', '.join(f.tools) or 'unknown'}\nHuman validation status: {f.validation_status}"
    )


def retrieval_query(f: FindingInput) -> str:
    scanner = " ".join(e.text[:400] for e in f.evidence if e.kind in ("scanner_result", "related_result"))
    cwes = " ".join(f"CWE-{c}" for c in f.cwe_ids)
    return re.sub(r"\s+", " ", f"{f.title} {cwes} {scanner}").strip()[:1500]


def _add_references(
    mat: _Material,
    kb: KnowledgeBase,
    query: str,
    opts: Options,
    query_embedder: Callable[[list[str]], list[list[float]]] | None,
) -> None:
    mode = opts.retrieval_mode
    try:
        hits = kb.search(query, k=opts.top_k, mode=mode, sources=opts.sources, query_embedder=query_embedder)
    except LookupError:
        hits = kb.search(query, k=opts.top_k, mode="bm25", sources=opts.sources)
        mode = "bm25"
    for h in hits:
        rid = f"R{h.rank}"
        c = h.chunk
        text = c["text"][:MAX_REF_CHARS]
        mat.references[rid] = f"{c['title']} {c['section']} {text}"
        mat.sections.append(
            (f"{rid} reference {c['source_id']}@{c['version']}: {c['title']} > {c['section']}"[:300], text)
        )
        mat.ref_records.append(
            {
                "id": rid,
                "chunk_id": c["chunk_id"],
                "source_id": c["source_id"],
                "version": c["version"],
                "title": c["title"],
                "section": c["section"],
                "uri": c["uri"],
                "license": c["license"],
                "cwe_ids": c["cwe_ids"],
                "score": h.score,
                "signals": h.signals,
                "retrieval_mode": mode,
            }
        )


def _parse(content: str, model_cls: type[Any]) -> dict[str, Any]:
    text = content.strip()
    if text.startswith("```"):
        text = re.sub(r"^```[a-zA-Z]*\n?|```$", "", text).strip()
    data = json.loads(text)
    out: dict[str, Any] = model_cls.model_validate(data).model_dump()
    return out


def _run(
    task: str, provider: Provider, mat: _Material, opts: Options
) -> tuple[dict[str, Any] | None, dict[str, Any]]:
    model_cls = TASK_MODELS[task]
    schema = inline_schema(model_cls)
    fingerprint = _sha(
        task + json.dumps(mat.sections, ensure_ascii=False) + provider.config.model + str(opts.seed)
    )
    nonce = fingerprint[:12] if opts.deterministic_nonce else secrets.token_hex(6)
    prompt = build(task, mat.sections, schema, nonce=nonce)
    messages = list(prompt.messages)
    meta: dict[str, Any] = {
        "prompt": {"version": prompt.version, "sha256": prompt.sha256},
        "input_fingerprint": fingerprint,
        "attempts": 0,
        "usage": [],
        "structured_mode": None,
        "provider_model": None,
    }
    last_error = ""
    for attempt in range(opts.repair_attempts + 1):
        meta["attempts"] = attempt + 1
        result = provider.chat(messages, schema, seed=opts.seed, temperature=opts.temperature)
        meta["usage"].append(result.usage.as_dict())
        meta["structured_mode"], meta["provider_model"] = result.structured, result.model
        try:
            return _parse(result.content, model_cls), meta
        except (json.JSONDecodeError, ValidationError) as exc:
            last_error = str(exc)[:400]
            meta["invalid_output_excerpt"] = result.content[:500]
            repair = f"The answer did not match the schema ({last_error}). Reply again with valid JSON only."
            messages = [
                *prompt.messages,
                {"role": "assistant", "content": result.content[:4000]},
                {"role": "user", "content": repair},
            ]
    meta["error"] = last_error
    return None, meta


def _record(
    task: str,
    provider: Provider,
    opts: Options,
    mat: _Material,
    out: dict[str, Any] | None,
    meta: dict[str, Any],
    grounding: dict[str, Any] | None,
    kb: KnowledgeBase | None,
    subject: dict[str, Any],
) -> dict[str, Any]:
    cited = set(out.get("references_used", [])) if out else set()
    for r in mat.ref_records:
        r["cited"] = r["id"] in cited
    return {
        "label": LABEL,
        "task": task,
        "status": "completed" if out is not None else "failed",
        "error_code": None if out is not None else ProblemCode.MODEL_OUTPUT_INVALID.value,
        "subject": subject,
        "output": out,
        "grounding": grounding,
        "references": mat.ref_records,
        "evidence_manifest": mat.manifest,
        "provider": {
            "kind": provider.config.kind,
            "model": provider.config.model,
            "locality": provider.config.locality,
            "reported_model": meta.get("provider_model"),
            "structured_mode": meta.get("structured_mode"),
        },
        "prompt": meta["prompt"],
        "input_fingerprint": meta["input_fingerprint"],
        "kb_snapshot_id": kb.snapshot_id() if (kb is not None and opts.use_retrieval) else None,
        "retrieval": {"enabled": opts.use_retrieval, "top_k": opts.top_k, "mode": opts.retrieval_mode},
        "seed": opts.seed,
        "temperature": opts.temperature,
        "attempts": meta["attempts"],
        "usage": meta["usage"],
        "invalid_output_excerpt": meta.get("invalid_output_excerpt") if out is None else None,
        "data_left_device": provider.config.locality == "remote",
        "consent_id": (opts.consent or {}).get("consent_id"),
        "redactions_applied": sorted(mat.redactions),
        "engine_version": __version__,
        "created_at": _now(),
    }


def analyze_finding(
    provider: Provider,
    finding: FindingInput,
    kb: KnowledgeBase | None,
    opts: Options,
    query_embedder: Callable[[list[str]], list[list[float]]] | None = None,
) -> dict[str, Any]:
    profile = _profile(provider, opts)
    mat = _Material()
    mat.sections.append(("F1 finding header", _header(finding)))
    mat.findings["F1"] = finding.title
    _add_evidence(mat, finding, profile)
    if opts.use_retrieval and kb is not None:
        _add_references(mat, kb, retrieval_query(finding), opts, query_embedder)
    out, meta = _run("finding_analysis", provider, mat, opts)
    grounding = None
    if out is not None:
        g = Grounder(mat.evidence, mat.references, mat.findings, kb.known_cwes() if kb is not None else None)
        out = g.finding_analysis(out)
        grounding = g.report.as_dict()
    return _record(
        "finding_analysis", provider, opts, mat, out, meta, grounding, kb, {"finding_id": finding.finding_id}
    )


def review_correlation(
    provider: Provider, first: FindingInput, second: FindingInput, opts: Options
) -> dict[str, Any]:
    profile = _profile(provider, opts)
    mat = _Material()
    mat.sections.append(("F1 finding header", _header(first)))
    nxt = _add_evidence(mat, first, profile, 1, "F1 ")
    mat.sections.append(("F2 finding header", _header(second)))
    _add_evidence(mat, second, profile, nxt, "F2 ")
    mat.findings = {"F1": first.title, "F2": second.title}
    opts.use_retrieval = False
    out, meta = _run("correlation_review", provider, mat, opts)
    grounding = None
    if out is not None:
        g = Grounder(mat.evidence, {}, mat.findings)
        out = g.correlation_review(out)
        grounding = g.report.as_dict()
    return _record(
        "correlation_review",
        provider,
        opts,
        mat,
        out,
        meta,
        grounding,
        None,
        {"finding_ids": [first.finding_id, second.finding_id]},
    )


def summarize_assessment(
    provider: Provider, assessment_id: str, items: list[dict[str, Any]], opts: Options
) -> dict[str, Any]:
    """`items`: ringkasan temuan (title, severity, cwe_ids, validation_status, ai_hypothesis opsional)."""
    profile = _profile(provider, opts)
    mat = _Material()
    confirmed: set[str] = set()
    for i, it in enumerate(items[:60], start=1):
        fid = f"F{i}"
        line = (
            f"{it.get('title', '')} | severity {it.get('severity', 'unknown')} | "
            f"{', '.join(f'CWE-{c}' for c in it.get('cwe_ids', []))} | "
            f"validation {it.get('validation_status', 'not_validated')}"
            f" | AI hypothesis {it.get('ai_hypothesis') or 'none'}"
        )
        red = redact(line, profile)
        mat.redactions |= red.applied
        mat.findings[fid] = red.text
        mat.sections.append((f"{fid} finding", red.text))
        mat.manifest.append({"id": fid, "finding_id": it.get("finding_id"), "sha256": _sha(line)})
        if it.get("validation_status") in ("confirmed", "fixed_verified"):
            confirmed.add(fid)
    opts.use_retrieval = False
    out, meta = _run("assessment_summary", provider, mat, opts)
    grounding = None
    if out is not None:
        g = Grounder({}, {}, mat.findings)
        out = g.assessment_summary(out, confirmed)
        grounding = g.report.as_dict()
    return _record(
        "assessment_summary",
        provider,
        opts,
        mat,
        out,
        meta,
        grounding,
        None,
        {"assessment_id": assessment_id},
    )
