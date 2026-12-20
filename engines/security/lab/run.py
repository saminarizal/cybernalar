"""CLI eksperimen A-D. Contoh:

    python -m lab.run dataset --bench /path/BenchmarkPython --reports bandit.json semgrep.json \
        --out research/run
    python -m lab.run kb --out research/run/kb --cheatsheets /path/CheatSheetSeries --top10 /path/Top10 \
        [--cwe-xml cwec.xml.zip] [--nist SP800-218.pdf] [--embed-model nomic-embed-text]
    python -m lab.run analyze --run research/run --condition B --model qwen3:4b --shard 0/8
    python -m lab.run evaluate --run research/run
    python -m lab.run resources --models qwen3:4b,qwen2.5:7b --run research/run --n 5

Kondisi: A = hasil alat apa adanya; B = analisis LLM tanpa rujukan; C = analisis LLM + RAG;
D = C + prioritas kontekstual TOPSIS (dievaluasi di `evaluate`, bersama ablasi tanpa AI dan dengan B).
"""

from __future__ import annotations

import argparse
import json
import os
import platform
import sys
import threading
import time
from dataclasses import replace
from pathlib import Path
from typing import Any

import numpy as np

from app import __version__
from app.ai.analysis import Options, analyze_finding, retrieval_query
from app.ai.prompts import PROMPT_VERSION
from app.ai.providers import ProviderConfig, make_provider
from app.ai.schemas import FindingInput
from app.kb.ingest import from_local
from app.kb.store import KnowledgeBase
from app.prioritization.criteria import FindingFacts
from lab import benchmark, metrics
from lab.benchmark import Unit

SEED = 20261220


def _provider(args: argparse.Namespace) -> Any:
    kind = args.provider
    base = args.base_url or ("http://127.0.0.1:11434" if kind == "ollama" else "http://127.0.0.1:20128/v1")
    cred = os.environ.get("CN_PROVIDER_CREDENTIAL") if kind != "ollama" else None
    think = False if args.model.startswith(("qwen3", "deepseek-r1", "gpt-oss")) else None
    return make_provider(
        ProviderConfig(kind, base, args.model, args.timeout, cred, args.embed_model, args.num_ctx, think)
    )


def cmd_dataset(args: argparse.Namespace) -> None:
    units, manifest = benchmark.build(
        Path(args.bench), [Path(r) for r in args.reports], tuple(args.path_base)
    )
    manifest["benchmark_commit"] = args.bench_commit
    manifest["scanner_versions"] = json.loads(args.scanner_versions) if args.scanner_versions else None
    benchmark.write(units, manifest, Path(args.out))
    print(json.dumps(manifest["labels"]))


def cmd_kb(args: argparse.Namespace) -> None:
    kb = KnowledgeBase(Path(args.out))
    plan = [
        ("owasp-cheatsheets", args.cheatsheets),
        ("owasp-top10-2025", args.top10),
        ("mitre-cwe", args.cwe_xml),
        ("nist-sp-800-218", args.nist),
    ]
    for sid, path in plan:
        if path:
            meta, version, docs = from_local(sid, Path(path))
            print(json.dumps(kb.add_snapshot(meta, version, docs)))
    embedder = None
    if args.embed_model:
        prov = make_provider(
            ProviderConfig(
                "ollama",
                args.base_url or "http://127.0.0.1:11434",
                args.embed_model,
                600.0,
                None,
                args.embed_model,
            )
        )
        embedder = prov.embed
    print(json.dumps(kb.build_index(embedder, args.embed_model)))


def _shard(units: list[Unit], spec: str | None) -> list[Unit]:
    if not spec:
        return units
    i, n = (int(x) for x in spec.split("/"))
    return [u for k, u in enumerate(units) if k % n == i]


def scored(units: list[Unit], secondary: bool = False) -> list[Unit]:
    key = "label_secondary" if secondary else "label"
    return [u for u in units if getattr(u, key) != "unscored"]


def cmd_analyze(args: argparse.Namespace) -> None:
    run = Path(args.run)
    units = scored(benchmark.load(run / "units.jsonl"), args.secondary)
    if args.limit:
        rng = np.random.default_rng(SEED)
        idx = sorted(rng.choice(len(units), size=min(args.limit, len(units)), replace=False))
        units = [units[i] for i in idx]
    units = _shard(units, args.shard)
    out_path = (
        run
        / f"condition-{args.condition}"
        / f"{args.model.replace(':', '_').replace('/', '_')}"
        / f"shard-{(args.shard or '0/1').replace('/', 'of')}.jsonl"
    )
    out_path.parent.mkdir(parents=True, exist_ok=True)
    done = set()
    if out_path.exists():
        done = {
            json.loads(line)["subject"]["finding_id"]
            for line in out_path.read_text().splitlines()
            if line.strip()
        }
    provider = _provider(args)
    kb = KnowledgeBase(run / "kb") if args.condition == "C" else None
    embedder = None
    if kb is not None and (kb.catalog().get("index") or {}).get("embed_model"):
        emb = make_provider(
            ProviderConfig(
                "ollama",
                args.base_url or "http://127.0.0.1:11434",
                args.embed_model or "nomic-embed-text",
                120.0,
                None,
                args.embed_model or "nomic-embed-text",
            )
        )
        embedder = emb.embed
    opts = Options(
        use_retrieval=args.condition == "C",
        top_k=args.top_k,
        retrieval_mode=args.retrieval_mode,
        seed=SEED % 100000,
        temperature=0.0,
        deterministic_nonce=True,
        consent={
            "consent_id": "00000000-0000-0000-0000-000000000000",
            "expires_at": "2999-01-01T00:00:00Z",
            "data_categories": ["public_benchmark"],
        }
        if args.provider != "ollama"
        else None,
    )
    with out_path.open("a", encoding="utf-8") as fh:
        for n, u in enumerate(units, start=1):
            if u.finding["finding_id"] in done:
                continue
            started = time.monotonic()
            try:
                rec = analyze_finding(
                    provider, FindingInput.model_validate(u.finding), kb, replace(opts), embedder
                )
            except Exception as exc:
                rec = {
                    "task": "finding_analysis",
                    "status": "failed",
                    "error_code": type(exc).__name__,
                    "subject": {"finding_id": u.finding["finding_id"]},
                    "usage": [],
                    "attempts": 0,
                }
            rec["wall_ms"] = round((time.monotonic() - started) * 1000, 1)
            fh.write(json.dumps(rec, ensure_ascii=False) + "\n")
            fh.flush()
            print(
                f"[{args.condition}] {n}/{len(units)} {u.unit_id} {rec['status']} {rec['wall_ms']:.0f}ms",
                flush=True,
            )


def _load_records(run: Path, condition: str, model: str) -> dict[str, dict[str, Any]]:
    folder = run / f"condition-{condition}" / model.replace(":", "_").replace("/", "_")
    out: dict[str, dict[str, Any]] = {}
    for f in sorted(folder.glob("shard-*.jsonl")):
        for line in f.read_text(encoding="utf-8").splitlines():
            if line.strip():
                rec = json.loads(line)
                out[rec["subject"]["finding_id"]] = rec
    return out


def hypothesis(rec: dict[str, Any] | None) -> str | None:
    if not rec or rec.get("status") != "completed":
        return None
    return str(rec["output"]["assessment"]["hypothesis"])


def _facts(u: Unit, hyp: str | None) -> FindingFacts:
    return FindingFacts(
        u.unit_id,
        u.severity if u.severity in ("critical", "high", "medium", "low", "info") else "unknown",  # type: ignore[arg-type]
        tool_confidence=u.confidence if u.confidence in ("high", "medium", "low") else None,  # type: ignore[arg-type]
        tool_count=len(u.tools),
        ai_hypothesis=hyp,
    )


def _rank(
    units: list[Unit], hyps: dict[str, str | None], method: str, weighting: str, use_ai: bool
) -> list[str]:
    from app.prioritization.mcdm import PrioritizationRequest, prioritize

    res = prioritize(
        PrioritizationRequest(
            [_facts(u, hyps.get(u.unit_id)) for u in units],
            method=method,  # type: ignore[arg-type]
            weighting=weighting,  # type: ignore[arg-type]
            use_ai_hypothesis=use_ai,
        )
    )
    return [i["finding_id"] for i in res["items"]]


def ranking_block(
    units: list[Unit], hyp_b: dict[str, str | None], hyp_c: dict[str, str | None], samples: int
) -> dict[str, Any]:
    label = {u.unit_id: int(u.label == "TP") for u in units}
    variants = {
        "A_severity_only": ("severity_only", "equal", False, {}),
        "prio_v1_no_ai": ("prio_v1", "equal", False, {}),
        "topsis_no_ai": ("topsis", "equal", False, {}),
        "topsis_entropy_no_ai": ("topsis", "entropy", False, {}),
        "topsis_with_B": ("topsis", "equal", True, hyp_b),
        "D_topsis_with_C": ("topsis", "equal", True, hyp_c),
        "D_topsis_entropy_with_C": ("topsis", "entropy", True, hyp_c),
    }
    out: dict[str, Any] = {}
    orders = {}
    for name, (method, weighting, use_ai, hyps) in variants.items():
        if use_ai and not hyps:
            continue
        order = _rank(units, hyps, method, weighting, use_ai)
        orders[name] = (method, weighting, use_ai, hyps)
        out[name] = metrics.ranking_scores([label[i] for i in order])
    # Bootstrap berpasangan atas unit: perbedaan average precision terhadap baseline.
    rng = np.random.default_rng(SEED)
    comparisons = [
        ("D_topsis_with_C", "A_severity_only"),
        ("D_topsis_with_C", "topsis_no_ai"),
        ("D_topsis_with_C", "topsis_with_B"),
        ("topsis_no_ai", "A_severity_only"),
        ("prio_v1_no_ai", "A_severity_only"),
    ]
    diffs: dict[str, list[float]] = {f"{a}-vs-{b}": [] for a, b in comparisons if a in orders and b in orders}
    for _ in range(samples):
        idx = rng.integers(0, len(units), len(units))
        sample = [units[i] for i in idx]
        # Unit ganda dari resampling diberi ID unik agar diperingkat sebagai alternatif terpisah.
        uniq = [Unit(**{**_asdict(u), "unit_id": f"{u.unit_id}#{k}"}) for k, u in enumerate(sample)]
        lab = {f"{u.unit_id}#{k}": int(u.label == "TP") for k, u in enumerate(sample)}
        ap = {}
        for name in {n for pair in diffs for n in pair.split("-vs-")}:
            method, weighting, use_ai, hyps = orders[name]
            h = {f"{u.unit_id}#{k}": hyps.get(u.unit_id) for k, u in enumerate(sample)}
            ap[name] = metrics.ranking_scores([lab[i] for i in _rank(uniq, h, method, weighting, use_ai)])[
                "average_precision"
            ]
        for key in diffs:
            a, b = key.split("-vs-")
            va, vb = ap[a], ap[b]
            if va is not None and vb is not None:
                diffs[key].append(va - vb)
    out["paired_bootstrap_ap_difference"] = {
        k: {
            "mean": round(float(np.mean(v)), 4),
            "ci95": [round(float(np.percentile(v, 2.5)), 4), round(float(np.percentile(v, 97.5)), 4)],
            "samples": len(v),
        }
        for k, v in diffs.items()
        if v
    }
    return out


def _asdict(u: Unit) -> dict[str, Any]:
    from dataclasses import asdict

    return asdict(u)


def cmd_evaluate(args: argparse.Namespace) -> None:
    run = Path(args.run)
    all_units = benchmark.load(run / "units.jsonl")
    units = scored(all_units)
    rec_b = _load_records(run, "B", args.model)
    rec_c = _load_records(run, "C", args.model)
    common = [u for u in units if u.unit_id in rec_b and u.unit_id in rec_c] if (rec_b and rec_c) else []
    evaluated = common or [u for u in units if u.unit_id in (rec_b or rec_c)] or units
    labels = [u.label == "TP" for u in evaluated]
    result: dict[str, Any] = {
        "engine_version": __version__,
        "prompt_version": PROMPT_VERSION,
        "model": args.model,
        "dataset_manifest": json.loads((run / "dataset-manifest.json").read_text()),
        "kb_catalog": KnowledgeBase(run / "kb").catalog() if (run / "kb").exists() else None,
        "units_scored_total": len(units),
        "units_evaluated": len(evaluated),
        "evaluation_set": "units analysed under both B and C" if common else "all scored units",
        "triage": {},
        "mcnemar": {},
        "grounding": {},
        "references": {},
    }
    keep_a = [True] * len(evaluated)
    result["triage"]["A_scanner_as_reported"] = metrics.triage_report(labels, keep_a, args.bootstrap)
    correct: dict[str, list[bool]] = {"A": [y == k for y, k in zip(labels, keep_a, strict=True)]}
    for name, recs in (("B", rec_b), ("C", rec_c)):
        if not recs:
            continue
        keep = [hypothesis(recs.get(u.unit_id)) != "likely_false_positive" for u in evaluated]
        result["triage"][f"{name}_llm{'_rag' if name == 'C' else ''}"] = metrics.triage_report(
            labels, keep, args.bootstrap
        )
        decisive = [(u.label == "TP", hypothesis(recs.get(u.unit_id))) for u in evaluated]
        decisive = [(y, h) for y, h in decisive if h in ("likely_true_positive", "likely_false_positive")]
        result["triage"][f"{name}_decisive_only"] = {
            "coverage": round(len(decisive) / len(evaluated), 4) if evaluated else None,
            **(
                metrics.triage_scores(
                    [y for y, _ in decisive], [h == "likely_true_positive" for _, h in decisive]
                )
                if decisive
                else {}
            ),
        }
        correct[name] = [y == k for y, k in zip(labels, keep, strict=True)]
        result["grounding"][name] = metrics.grounding_summary(
            [recs[u.unit_id] for u in evaluated if u.unit_id in recs]
        )
        result["references"][name] = metrics.reference_relevance(
            [recs[u.unit_id] for u in evaluated if u.unit_id in recs],
            {u.unit_id: u.expected_cwe for u in evaluated},
        )
    for a, b in (("A", "B"), ("A", "C"), ("B", "C")):
        if a in correct and b in correct:
            result["mcnemar"][f"{a}_vs_{b}"] = metrics.mcnemar_exact(correct[a], correct[b])
    hyp_b = {u: hypothesis(r) for u, r in rec_b.items()}
    hyp_c = {u: hypothesis(r) for u, r in rec_c.items()}
    result["ranking"] = ranking_block(evaluated, hyp_b, hyp_c, args.rank_bootstrap)
    if (run / "kb").exists():
        result["retrieval"] = retrieval_eval(KnowledgeBase(run / "kb"), units, args)
    out = run / f"results-{args.model.replace(':', '_')}.json"
    out.write_text(json.dumps(result, indent=1, ensure_ascii=False), encoding="utf-8")
    print(json.dumps({k: result[k] for k in ("units_evaluated", "triage", "mcnemar")}, indent=1)[:4000])


def retrieval_eval(kb: KnowledgeBase, units: list[Unit], args: argparse.Namespace) -> dict[str, Any]:
    embedder = None
    info = kb.catalog().get("index") or {}
    if info.get("embed_model") and not args.no_dense:
        prov = make_provider(
            ProviderConfig(
                "ollama",
                args.base_url or "http://127.0.0.1:11434",
                info["embed_model"],
                120.0,
                None,
                info["embed_model"],
            )
        )
        embedder = prov.embed
    out: dict[str, Any] = {
        "relevance": "chunk maps the test category CWE (cwe_ids); proxy, not human judgement",
        "snapshot_id": kb.snapshot_id(),
    }
    for mode in ("bm25", "dense", "hybrid"):
        if mode != "bm25" and embedder is None:
            continue
        ranked = []
        for u in units:
            hits = kb.search(
                retrieval_query(FindingInput.model_validate(u.finding)),
                k=10,
                mode=mode,
                query_embedder=embedder,
            )
            ranked.append([int(u.expected_cwe in h.chunk["cwe_ids"]) for h in hits])
        out[mode] = metrics.retrieval_scores(ranked)
    return out


def cmd_resources(args: argparse.Namespace) -> None:
    """Ukur pemakaian RAM dan latensi model lokal pada mesin ini (laptop atau runner CI)."""
    import psutil

    run = Path(args.run)
    units = scored(benchmark.load(run / "units.jsonl"))
    rng = np.random.default_rng(SEED)
    sample = [units[i] for i in sorted(rng.choice(len(units), size=min(args.n, len(units)), replace=False))]
    vm = psutil.virtual_memory()
    report: dict[str, Any] = {
        "host": {
            "platform": platform.platform(),
            "python": sys.version.split()[0],
            "cpu": platform.processor() or platform.machine(),
            "logical_cpus": psutil.cpu_count(),
            "ram_total_gb": round(vm.total / 2**30, 2),
            "label": args.host_label,
        },
        "models": [],
    }
    kb = KnowledgeBase(run / "kb") if (run / "kb").exists() else None
    for model in args.models.split(","):
        args.model = model
        provider = _provider(args)
        peak = {"rss": 0}
        stop = threading.Event()

        def sample_rss(stop: threading.Event = stop, peak: dict[str, int] = peak) -> None:
            while not stop.is_set():
                total = sum(
                    p.info["memory_info"].rss
                    for p in psutil.process_iter(["name", "memory_info"])
                    if p.info["name"] and "ollama" in p.info["name"].lower() and p.info["memory_info"]
                )
                peak["rss"] = max(peak["rss"], total)
                stop.wait(0.5)

        thread = threading.Thread(target=sample_rss, daemon=True)
        thread.start()
        rows = []
        for condition in ("B", "C"):
            for u in sample:
                rec = analyze_finding(
                    provider,
                    FindingInput.model_validate(u.finding),
                    kb if condition == "C" else None,
                    Options(
                        use_retrieval=condition == "C" and kb is not None,
                        retrieval_mode="bm25",
                        deterministic_nonce=True,
                        seed=SEED % 100000,
                    ),
                )
                for use in rec["usage"]:
                    rows.append({"condition": condition, "status": rec["status"], **use})
        stop.set()
        thread.join()
        running = provider.running() if hasattr(provider, "running") else []
        pr_tps = [
            r["prompt_tokens"] / (r["prompt_eval_ms"] / 1000)
            for r in rows
            if r.get("prompt_tokens") and r.get("prompt_eval_ms")
        ]
        report["models"].append(
            {
                "model": model,
                "calls": len(rows),
                "failed": sum(1 for r in rows if r["status"] != "completed"),
                "first_load_ms": rows[0].get("load_ms") if rows else None,
                "latency_ms_median": {
                    c: _median([r["total_ms"] for r in rows if r["condition"] == c and r.get("total_ms")])
                    for c in ("B", "C")
                },
                "prompt_tokens_median": {
                    c: _median(
                        [r["prompt_tokens"] for r in rows if r["condition"] == c and r.get("prompt_tokens")]
                    )
                    for c in ("B", "C")
                },
                "prompt_tokens_per_s_median": _median(pr_tps),
                "output_tokens_per_s_median": _median(
                    [r["output_tokens_per_s"] for r in rows if r.get("output_tokens_per_s")]
                ),
                "ollama_peak_rss_gb": round(peak["rss"] / 2**30, 2),
                "ollama_ps": running,
            }
        )
    out = run / f"resources-{args.host_label}.json"
    out.write_text(json.dumps(report, indent=1), encoding="utf-8")
    print(json.dumps(report, indent=1))


def _median(vals: list[float]) -> float | None:
    return round(float(np.median(vals)), 2) if vals else None


def main(argv: list[str] | None = None) -> None:
    p = argparse.ArgumentParser(prog="lab.run")
    sub = p.add_subparsers(dest="cmd", required=True)
    d = sub.add_parser("dataset")
    d.add_argument("--bench", required=True)
    d.add_argument("--reports", nargs="+", required=True)
    d.add_argument("--out", required=True)
    d.add_argument("--bench-commit")
    d.add_argument("--scanner-versions")
    d.add_argument("--path-base", action="append", default=[])
    k = sub.add_parser("kb")
    k.add_argument("--out", required=True)
    for opt in ("--cheatsheets", "--top10", "--cwe-xml", "--nist", "--embed-model", "--base-url"):
        k.add_argument(opt)
    for name in ("analyze", "evaluate", "resources"):
        s = sub.add_parser(name)
        s.add_argument("--run", required=True)
        s.add_argument("--model", default="qwen3:4b")
        s.add_argument("--models", default="qwen3:4b")
        s.add_argument("--provider", choices=["ollama", "openai_compatible", "9router"], default="ollama")
        s.add_argument("--base-url")
        s.add_argument("--embed-model", default="nomic-embed-text")
        s.add_argument("--timeout", type=float, default=600.0)
        s.add_argument("--num-ctx", type=int, default=8192)
        s.add_argument("--condition", choices=["B", "C"], default="B")
        s.add_argument("--shard")
        s.add_argument("--limit", type=int)
        s.add_argument("--secondary", action="store_true")
        s.add_argument("--top-k", type=int, default=4)
        s.add_argument("--retrieval-mode", default="hybrid")
        s.add_argument("--bootstrap", type=int, default=2000)
        s.add_argument("--rank-bootstrap", type=int, default=300)
        s.add_argument("--no-dense", action="store_true")
        s.add_argument("--n", type=int, default=5)
        s.add_argument("--host-label", default=platform.node() or "host")
    args = p.parse_args(argv)
    {
        "dataset": cmd_dataset,
        "kb": cmd_kb,
        "analyze": cmd_analyze,
        "evaluate": cmd_evaluate,
        "resources": cmd_resources,
    }[args.cmd](args)


if __name__ == "__main__":
    main()
