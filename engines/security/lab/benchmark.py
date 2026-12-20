"""Dataset berlabel dari OWASP Benchmark for Python (v0.1, GPL-3.0).

Repositori Benchmark diklon saat eksperimen dan tidak disalin ke repo CyberNalar.

Laporan Bandit dan Semgrep diproses dengan importer dan korelasi CyberNalar yang sama dengan produk sehingga
unit eksperimen = temuan ternormalisasi yang dilihat analis.

Aturan label utama (sama dengan BenchmarkUtils, `BenchmarkScore.compare`): temuan di berkas uji T dinilai
hanya bila salah satu CWE-nya sama persis dengan CWE kategori T. Label = TP bila T benar-benar rentan, FP bila
tidak. Temuan lain berlabel `unscored` dan tidak masuk metrik utama. Analisis sekunder memakai peta kesetaraan
(EQUIVALENT_RULES) yang ditulis penulis dan dilaporkan terpisah.
"""

from __future__ import annotations

import csv
import hashlib
import json
import re
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Any

from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.registry import parse_report

_TEST = re.compile(r"(BenchmarkTest\d{5})")
_HEADER = re.compile(r"^\s*'''.*?'''\s*", re.S)

# Peta sekunder (tool, rule) -> CWE kategori Benchmark. Bukan aturan resmi;
# hanya untuk analisis sensitivitas label.
EQUIVALENT_RULES: dict[tuple[str, str], int] = {
    **{("bandit", r): 328 for r in ("B303", "B324")},
    **{
        ("bandit", r): 611
        for r in (
            "B313",
            "B314",
            "B315",
            "B316",
            "B317",
            "B318",
            "B319",
            "B320",
            "B405",
            "B406",
            "B407",
            "B408",
            "B409",
            "B410",
            "B411",
        )
    },
    **{("bandit", r): 94 for r in ("B102", "B307")},
    **{("bandit", r): 502 for r in ("B301", "B403", "B506")},
}
EQUIVALENT_CWE = {95: 94, 327: 328}


@dataclass(slots=True)
class Expected:
    test: str
    category: str
    real: bool
    cwe: int


@dataclass(slots=True)
class Unit:
    unit_id: str
    test_case: str
    category: str
    real: bool
    expected_cwe: int
    label: str
    label_secondary: str
    cwe_ids: list[int]
    tools: list[str]
    rule_ids: list[str]
    severity: str
    confidence: str | None
    finding: dict[str, Any] = field(default_factory=dict)


def read_expected(path: Path) -> dict[str, Expected]:
    out = {}
    with path.open(encoding="utf-8") as fh:
        for row in csv.reader(fh):
            if not row or row[0].startswith("#"):
                continue
            out[row[0].strip()] = Expected(
                row[0].strip(), row[1].strip(), row[2].strip() == "true", int(row[3])
            )
    return out


def code_window(source: str, start_line: int | None) -> str:
    """Seluruh berkas uji tanpa header lisensi, bernomor baris (berkas Benchmark pendek, ±60 baris)."""
    stripped = _HEADER.sub("", source, count=1)
    offset = source[: len(source) - len(stripped)].count("\n")
    lines = stripped.splitlines()
    marker = (start_line or 0) - offset
    return "\n".join(
        f"{i + 1 + offset:4d}{'>' if i + 1 == marker else ' '} {ln}" for i, ln in enumerate(lines)
    )[:6000]


def _label(cwes: list[int], exp: Expected, members: list[dict[str, Any]], secondary: bool) -> str:
    match = exp.cwe in cwes
    if secondary and not match:
        mapped = {EQUIVALENT_CWE.get(c, c) for c in cwes}
        mapped |= {
            EQUIVALENT_RULES[(m["tool"], m["rule"])]
            for m in members
            if (m["tool"], m["rule"]) in EQUIVALENT_RULES
        }
        match = exp.cwe in mapped
    if not match:
        return "unscored"
    return "TP" if exp.real else "FP"


def build(
    bench_root: Path, reports: list[Path], path_bases: tuple[str, ...] = ()
) -> tuple[list[Unit], dict[str, Any]]:
    expected_file = next(bench_root.glob("expectedresults-*.csv"))
    expected = read_expected(expected_file)
    raws = []
    tool_versions = {}
    for report in reports:
        ctx = ParseContext(Limits(), CancelToken(), path_bases=(str(bench_root) + "/", *path_bases))
        parsed, _, parser = parse_report(report.read_bytes(), report.name, ctx)
        tool_versions[report.name] = {
            "tool": parsed.tool_name,
            "version": parsed.tool_version,
            "format": parsed.detected_format,
            "parser": parser,
            "results": len(parsed.results),
        }
        raws.extend(parsed.results)
    from app.importers.correlate import correlate

    units: list[Unit] = []
    for cand in correlate(raws):
        info = cand.to_json()
        uri = info["location"]["uri"] or ""
        m = _TEST.search(uri)
        if not m or m.group(1) not in expected:
            continue
        exp = expected[m.group(1)]
        members: list[dict[str, Any]] = [
            {
                "tool": r.tool_name.lower(),
                "rule": r.rule_id or "",
                "message": r.message or "",
                "line": r.location.start_line,
                "cwe": list(r.cwe_ids),
                "severity": r.reported_severity,
                "confidence": r.reported_confidence,
            }
            for r in cand.members
        ]
        code_path = bench_root / "testcode" / f"{exp.test}.py"
        source = code_path.read_text(encoding="utf-8", errors="replace") if code_path.exists() else ""
        evidence = [
            {
                "kind": "scanner_result",
                "source": f"{x['tool']} {x['rule']}"[:200],
                "text": (
                    f"{x['tool']} rule {x['rule']} (CWE {', '.join(map(str, x['cwe'])) or '-'}, "
                    f"severity {x['severity']}, confidence {x['confidence'] or '-'}) "
                    f"at line {x['line']}: {x['message']}"
                )[:3000],
            }
            for x in members
        ]
        if source:
            evidence.append(
                {
                    "kind": "code_snippet",
                    "source": f"testcode/{exp.test}.py",
                    "text": code_window(source, info["location"]["start_line"]),
                }
            )
        finding = {
            "finding_id": cand.fingerprint[:16],
            "title": info["title"][:500],
            "category": "code",
            "cwe_ids": info["cwe_ids"][:10],
            "reported_severity": info["severity"],
            "tools": info["tools"],
            "evidence": evidence,
        }
        units.append(
            Unit(
                unit_id=cand.fingerprint[:16],
                test_case=exp.test,
                category=exp.category,
                real=exp.real,
                expected_cwe=exp.cwe,
                label=_label(info["cwe_ids"], exp, members, False),
                label_secondary=_label(info["cwe_ids"], exp, members, True),
                cwe_ids=info["cwe_ids"],
                tools=info["tools"],
                rule_ids=sorted({str(x["rule"]) for x in members}),
                severity=info["severity"],
                confidence=info["confidence"],
                finding=finding,
            )
        )
    units.sort(key=lambda u: (u.test_case, u.unit_id))
    manifest = {
        "dataset": "OWASP Benchmark for Python",
        "expected_results": expected_file.name,
        "expected_results_sha256": hashlib.sha256(expected_file.read_bytes()).hexdigest(),
        "test_cases": len(expected),
        "reports": tool_versions,
        "units": len(units),
        "labels": {k: sum(1 for u in units if u.label == k) for k in ("TP", "FP", "unscored")},
        "labels_secondary": {
            k: sum(1 for u in units if u.label_secondary == k) for k in ("TP", "FP", "unscored")
        },
        "label_rule": (
            "exact CWE match with test category (BenchmarkUtils compare); secondary: author equivalence map"
        ),
        "preprocessing": "GPL header docstring removed from code evidence; file shown with line numbers",
    }
    return units, manifest


def write(units: list[Unit], manifest: dict[str, Any], out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    with (out / "units.jsonl").open("w", encoding="utf-8") as fh:
        for u in units:
            fh.write(json.dumps(asdict(u), ensure_ascii=False) + "\n")
    (out / "dataset-manifest.json").write_text(json.dumps(manifest, indent=1), encoding="utf-8")


def load(path: Path) -> list[Unit]:
    with path.open(encoding="utf-8") as fh:
        return [Unit(**json.loads(line)) for line in fh if line.strip()]
