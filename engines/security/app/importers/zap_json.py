"""Importer laporan ZAP templat `traditional-json` / `traditional-json-plus`, dukungan L3.

Satu instance alert menjadi satu hasil mentah. Nilai cookie dan header otorisasi di bukti
disamarkan sebelum disimpan.
"""

from __future__ import annotations

import re
from typing import Any

from app.importers.base import (
    Confidence,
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
    iter_with_index,
    mask_secret,
    pointer,
)

RISK: dict[str, Severity] = {"3": "high", "2": "medium", "1": "low", "0": "info"}
# ZAP: 0 = False Positive (ditandai pengguna ZAP), 1 Low, 2 Medium, 3 High, 4 User Confirmed.
CONFIDENCE: dict[str, Confidence] = {"4": "high", "3": "high", "2": "medium", "1": "low", "0": "low"}
_SENSITIVE_HEADER = re.compile(
    r"(?im)^(?P<h>(?:set-)?cookie|authorization|proxy-authorization)\s*:\s*(?P<v>.+)$"
)
_COOKIE_PAIR = re.compile(r"(?P<n>[^=;\s]+)=(?P<v>[^;\s]+)")


def mask_sensitive(text: str | None) -> tuple[str | None, bool]:
    """Menyamarkan nilai cookie/otorisasi pada bukti HTTP."""
    if not text:
        return text, False
    changed = False

    def header(match: re.Match[str]) -> str:
        nonlocal changed
        changed = True
        value = _COOKIE_PAIR.sub(lambda m: f"{m.group('n')}={mask_secret(m.group('v'))}", match.group("v"))
        if value == match.group("v"):
            value = mask_secret(value)
        return f"{match.group('h')}: {value}"

    masked = _SENSITIVE_HEADER.sub(header, text)
    return masked, changed


def _strip_html(text: str | None) -> str | None:
    if text is None:
        return None
    cleaned = re.sub(r"<[^>]+>", " ", text)
    return re.sub(r"\s+", " ", cleaned).strip() or None


class ZapJsonImporter:
    format_id = "zap-json"
    parser_version = "zap-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if as_str(doc.get("@programName")) == "ZAP" and isinstance(doc.get("site"), list):
            return 0.98
        sites = doc.get("site")
        if isinstance(sites, list) and any("alerts" in as_dict(s) for s in sites):
            return 0.8
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        sites = as_list(doc.get("site"))
        total = sum(
            len(as_list(as_dict(a).get("instances")))
            for s in sites
            for a in as_list(as_dict(s).get("alerts"))
        )
        results: list[RawResult] = []
        marked_fp = 0
        for s_index, site in iter_with_index(sites):
            site_name = as_str(site.get("@name"))
            for a_index, alert in iter_with_index(as_list(site.get("alerts"))):
                alert_fields = {k: v for k, v in alert.items() if k != "instances"}
                risk = as_str(alert.get("riskcode"))
                conf = as_str(alert.get("confidence"))
                marked_fp += conf == "0"
                cwe = as_str(alert.get("cweid"))
                title = as_str(alert.get("alert")) or as_str(alert.get("name"))
                for i_index, inst in iter_with_index(as_list(alert.get("instances"))):
                    ctx.tick(total)
                    evidence, ev_masked = mask_sensitive(as_str(inst.get("evidence")))
                    other, other_masked = mask_sensitive(as_str(inst.get("otherinfo")))
                    instance = {**inst, "evidence": evidence, "otherinfo": other}
                    for key in ("requestHeader", "responseHeader"):
                        if key in inst:
                            instance[key] = mask_sensitive(as_str(inst.get(key)))[0]
                    for key in ("requestBody", "responseBody"):
                        instance.pop(key, None)  # badan HTTP tidak disimpan (data minimisasi)
                    url = as_str(inst.get("uri")) or site_name or ""
                    results.append(
                        RawResult(
                            json_pointer=pointer("site", s_index, "alerts", a_index, "instances", i_index),
                            tool_name="ZAP",
                            rule_id=as_str(alert.get("alertRef")) or as_str(alert.get("pluginid")),
                            reported_level=as_str(alert.get("riskdesc")) or risk,
                            reported_severity=RISK.get(risk or "", "info"),
                            message=_strip_html(as_str(alert.get("desc"))),
                            finding_type="web",
                            title=title,
                            location=SourceLocation(uri=url),
                            cwe_ids=cwe_list([cwe] if cwe and cwe not in {"-1", "0"} else []),
                            reported_confidence=CONFIDENCE.get(conf or ""),
                            snippet=evidence,
                            help_uri=None,
                            web=WebRef(
                                method=as_str(inst.get("method")),
                                url=url,
                                param=as_str(inst.get("param")),
                            ),
                            secret_masked=ev_masked or other_masked,
                            raw_json={**alert_fields, "site": site_name, "instance": instance},
                        )
                    )
        if marked_fp:
            ctx.warnings.append(
                f"{marked_fp} alerts were marked False Positive in ZAP; still imported as tool results "
                "and needs analyst validation in CyberNalar."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="ZAP",
            tool_version=as_str(doc.get("@version")),
            results=results,
            warnings=ctx.warnings,
        )
