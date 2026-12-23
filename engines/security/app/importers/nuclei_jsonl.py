"""Importer JSON Lines Nuclei (`nuclei ... -jsonl-export <file>` atau `-jsonl`), dukungan L3.

Setiap baris menjadi satu temuan web. `rule_id` = `template-id[:matcher-name]` agar mis. setiap header
keamanan yang hilang menjadi temuan sendiri. Header otorisasi dan cookie di `curl-command`, `request`,
dan `response` disamarkan; disarankan menjalankan Nuclei dengan `-omit-raw`. Path template lokal
(`template-path`) dibuang dari data mentah karena hanya berisi path mesin pemindai.

CyberNalar tidak menjalankan Nuclei. Pengguna hanya mengimpor laporan dari target yang ia berwenang uji.
"""

from __future__ import annotations

import re
from typing import Any

from app.importers.base import (
    JsonLines,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    WebRef,
    as_dict,
    as_list,
    as_str,
    cwe_list,
    mask_secret,
    pointer,
    vuln_ids,
)
from app.importers.zap_json import mask_sensitive

SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "high": "high",
    "medium": "medium",
    "low": "low",
    "info": "info",
    "unknown": "info",
}
_CURL_HEADER = re.compile(
    r"""(?P<p>-H\s+(?P<q>['"])(?:(?:set-)?cookie|authorization|proxy-authorization|x-api-key)\s*:\s*)(?P<v>[^'"]+)(?P=q)""",
    re.IGNORECASE,
)


def _mask_curl(command: str | None) -> tuple[str | None, bool]:
    if not command:
        return command, False
    changed = False

    def repl(match: re.Match[str]) -> str:
        nonlocal changed
        changed = True
        return match.group("p") + mask_secret(match.group("v").strip()) + match.group("q")

    return _CURL_HEADER.sub(repl, command), changed


def _url(item: dict[str, Any]) -> str | None:
    matched = as_str(item.get("matched-at"))
    if matched and "://" in matched:
        return matched
    return as_str(item.get("url")) or matched


class NucleiJsonlImporter:
    format_id = "nuclei-jsonl"
    parser_version = "nuclei-jsonl-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, JsonLines) or not document.lines:
            return 0.0
        first = document.lines[0].value
        return 0.98 if "template-id" in first and isinstance(first.get("info"), dict) else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        lines = document.lines if isinstance(document, JsonLines) else ()
        results: list[RawResult] = []
        for item in lines:
            ctx.tick(len(lines))
            value = item.value
            info = as_dict(value.get("info"))
            classification = as_dict(info.get("classification"))
            template = as_str(value.get("template-id"))
            matcher = as_str(value.get("matcher-name"))
            reported = as_str(info.get("severity"))
            raw = {k: v for k, v in value.items() if k != "template-path"}
            masked = False
            for key in ("request", "response"):
                if isinstance(raw.get(key), str):
                    raw[key], changed = mask_sensitive(raw[key])
                    masked = masked or changed
            if isinstance(raw.get("curl-command"), str):
                raw["curl-command"], changed = _mask_curl(raw["curl-command"])
                masked = masked or changed
            url = _url(value)
            extracted = ", ".join(str(x) for x in as_list(value.get("extracted-results"))) or None
            name = as_str(info.get("name"))
            results.append(
                RawResult(
                    json_pointer=pointer(item.line - 1),
                    tool_name="Nuclei",
                    rule_id=f"{template}:{matcher}" if template and matcher else template,
                    reported_level=reported,
                    reported_severity=SEVERITY.get((reported or "").lower(), "info"),
                    message=" ".join(
                        x for x in (as_str(info.get("description")), as_str(info.get("impact"))) if x
                    )
                    or name,
                    title=f"{name} ({matcher})" if name and matcher else name,
                    finding_type="web",
                    location=SourceLocation(uri=url),
                    cwe_ids=cwe_list(as_list(classification.get("cwe-id"))),
                    vuln_ids=vuln_ids(as_list(classification.get("cve-id"))),
                    snippet=extracted,
                    help_uri=as_str(value.get("template-url")),
                    web=WebRef(method=None, url=url or "?", param=matcher),
                    secret_masked=masked,
                    raw_json=raw,
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Nuclei",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
