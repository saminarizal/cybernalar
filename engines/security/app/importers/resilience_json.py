"""Importer laporan uji ketahanan CyberNalar (`resilience-json`, ADR-0026), dukungan L3.

Laporan dibuat oleh engine sendiri (app/resilience/runner.py): satu entri `findings`
menjadi satu hasil mentah bertipe web. Metrik per langkah disimpan di `raw_json` sebagai bukti.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    WebRef,
    as_dict,
    as_list,
    as_str,
    iter_with_index,
    pointer,
)

SEVERITIES: frozenset[str] = frozenset({"critical", "high", "medium", "low", "info"})


class ResilienceJsonImporter:
    format_id = "resilience-json"
    parser_version = "resilience-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        target = as_dict(doc.get("target"))
        if "findings" in doc and "steps" in doc and "url" in target and "circuit_breaker" in doc:
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        findings = as_list(doc.get("findings"))
        breaker = as_dict(doc.get("circuit_breaker"))
        steps = as_list(doc.get("steps"))
        evidence = {
            "circuit_breaker": breaker,
            "limits": doc.get("limits"),
            "baseline": doc.get("baseline"),
            "steps": steps,
        }
        results: list[RawResult] = []
        for index, finding in iter_with_index(findings):
            ctx.tick(len(findings))
            item = as_dict(finding)
            severity = as_str(item.get("severity")) or "info"
            if severity not in SEVERITIES:
                severity = "info"
            web = as_dict(item.get("web"))
            url = as_str(web.get("url")) or as_str(as_dict(doc.get("target")).get("url")) or ""
            results.append(
                RawResult(
                    json_pointer=pointer("findings", index),
                    tool_name="Resilience tester",
                    rule_id=as_str(item.get("id")),
                    reported_level=severity,
                    reported_severity=cast_severity(severity),
                    message=as_str(item.get("message")),
                    finding_type="web",
                    title=as_str(item.get("title")),
                    location=SourceLocation(uri=url),
                    web=WebRef(method="GET", url=url),
                    raw_json={**item, "measurement": evidence},
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Resilience tester",
            tool_version=as_str(doc.get("schema")),
            results=results,
        )


def cast_severity(value: str) -> Severity:
    return value  # type: ignore[return-value]  # sudah divalidasi terhadap SEVERITIES
