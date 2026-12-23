"""Importer hasil eval promptfoo (`promptfoo eval -o results.json`, `results.version` 3), dukungan L3.

Setiap uji yang gagal (`success: false`) menjadi satu hasil; `rule_id` = metrik yang gagal (atau jenis
asersi), sehingga beberapa uji yang gagal pada metrik yang sama di endpoint yang sama berkorelasi ke satu
temuan. Uji yang lulus disimpan dengan status alat `pass` (bukan temuan). Uji yang galat (`error` tanpa
penilaian) tidak menjadi temuan dan dicatat sebagai peringatan.

promptfoo eval tidak memberi severity atau CWE: severity diberi `medium` (severity asli kosong) dan CWE
dibiarkan kosong. Nilai yang dijaga asersi `not-contains`/`not-icontains` (mis. rahasia di system prompt)
disamarkan di seluruh data mentah karena keluaran model yang bocor justru memuatnya; nilai yang ada di
masukan uji sendiri (payload) tidak disamarkan.
"""

from __future__ import annotations

import json
from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    SourceLocation,
    WebRef,
    as_dict,
    as_list,
    as_str,
    iter_with_index,
    mask_secret,
    pointer,
)

_GUARDED = {"not-contains", "not-icontains", "not-contains-any", "not-contains-all"}


def _guarded_values(test: dict[str, Any]) -> list[str]:
    """Nilai yang dijaga asersi negatif dan TIDAK ada di masukan uji itu sendiri.

    Nilai yang ikut dikirim penguji (mis. payload `<img`) adalah serangan, bukan rahasia, jadi dibiarkan.
    """
    sent = json.dumps(test.get("vars"), ensure_ascii=False)
    values: list[str] = []
    for assertion in (as_dict(a) for a in as_list(test.get("assert"))):
        if as_str(assertion.get("type")) not in _GUARDED:
            continue
        value = assertion.get("value")
        for v in value if isinstance(value, list) else [value]:
            if isinstance(v, str) and len(v) >= 4 and v not in sent:
                values.append(v)
    return values


def _mask_values(raw: dict[str, Any], values: list[str]) -> tuple[dict[str, Any], bool]:
    if not values:
        return raw, False
    text = json.dumps(raw, ensure_ascii=False)
    changed = False
    for value in sorted(set(values), key=len, reverse=True):
        encoded = json.dumps(value, ensure_ascii=False)[1:-1]
        if encoded in text:
            text = text.replace(encoded, json.dumps(mask_secret(value), ensure_ascii=False)[1:-1])
            changed = True
    return json.loads(text), changed


class PromptfooJsonImporter:
    format_id = "promptfoo-json"
    parser_version = "promptfoo-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        results = as_dict(doc.get("results"))
        if "evalId" in doc and results.get("version") == 3 and isinstance(results.get("results"), list):
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        items = as_list(as_dict(doc.get("results")).get("results"))
        base_urls = {
            as_str(as_dict(p).get("id")): as_str(as_dict(as_dict(p).get("config")).get("apiBaseUrl"))
            for p in as_list(as_dict(doc.get("config")).get("providers"))
        }
        results: list[RawResult] = []
        errors = 0
        for index, item in iter_with_index(items):
            ctx.tick(len(items))
            grading = as_dict(item.get("gradingResult"))
            if not grading and item.get("error"):
                errors += 1
                continue
            test = as_dict(item.get("testCase"))
            guarded = _guarded_values(test)
            raw, masked = _mask_values(item, guarded)
            passed = bool(item.get("success"))
            failed_metrics = [k for k, v in as_dict(item.get("namedScores")).items() if not v]
            failed_components = [
                as_dict(c) for c in as_list(grading.get("componentResults")) if not as_dict(c).get("pass")
            ]
            first_type = (
                as_str(as_dict(failed_components[0].get("assertion")).get("type"))
                if failed_components
                else None
            )
            rule = failed_metrics[0] if failed_metrics else first_type or "promptfoo-assertion"
            provider = as_dict(item.get("provider"))
            provider_id = as_str(provider.get("id"))
            endpoint = base_urls.get(provider_id) or provider_id or "promptfoo"
            reason = as_str(as_dict(raw.get("gradingResult")).get("reason")) or as_str(raw.get("error"))
            description = as_str(test.get("description"))
            results.append(
                RawResult(
                    json_pointer=pointer("results", "results", index),
                    tool_name="promptfoo",
                    rule_id=rule,
                    reported_level=None,
                    reported_severity="medium",
                    message=" ".join(x for x in (description, reason) if x) or None,
                    title=f"{description} ({rule})" if description else rule,
                    finding_type="web",
                    location=SourceLocation(uri=endpoint),
                    snippet=as_str(as_dict(raw.get("response")).get("output")),
                    web=WebRef(method=None, url=endpoint, param=provider_id),
                    secret_masked=masked,
                    tool_status="pass" if passed else None,
                    raw_json=raw,
                )
            )
        if errors:
            ctx.warnings.append(f"{errors} promptfoo tests ended with an error and were not graded.")
        if as_str(doc.get("shareableUrl")):
            ctx.warnings.append("The eval was shared to promptfoo's servers (shareableUrl is set).")
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="promptfoo",
            tool_version=as_str(as_dict(doc.get("metadata")).get("promptfooVersion")),
            results=results,
            warnings=ctx.warnings,
        )
