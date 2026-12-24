"""Importer ekspor XML isu Burp Suite (Report issues → XML), dukungan L2.

Diuji dengan contoh publik Burp 1.6.05 dan 2020.12.1 (suite uji DefectDojo, BSD-3-Clause), bukan
dengan pemindaian CyberNalar sendiri: pemindai Burp hanya ada di edisi Professional. DTD internal
ekspor Burp diterima; entitas dan referensi eksternal tetap ditolak oleh pemuat XML.

Permintaan/respons (base64) didekode dan header cookie/otorisasi disamarkan sebelum disimpan.
"""

from __future__ import annotations

import base64
import binascii
import re
import xml.etree.ElementTree as StdET
from typing import Any

from app.importers.base import (
    Confidence,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    WebRef,
    XmlDocument,
    pointer,
)
from app.importers.xml_util import plain, text
from app.importers.zap_json import mask_sensitive

SEVERITY: dict[str, Severity] = {"high": "high", "medium": "medium", "low": "low", "information": "info"}
CONFIDENCE: dict[str, Confidence] = {"certain": "high", "firm": "medium", "tentative": "low"}
_CWE = re.compile(r"CWE-(\d+)", re.IGNORECASE)
MAX_HTTP = 64 * 1024


def _decode(el: StdET.Element | None) -> str | None:
    if el is None or not el.text:
        return None
    raw = el.text.strip()
    if el.get("base64") == "true":
        try:
            raw = base64.b64decode(raw, validate=False).decode("utf-8", errors="replace")
        except (binascii.Error, ValueError):
            return None
    return raw[:MAX_HTTP] or None


class BurpXmlImporter:
    format_id = "burp-xml"
    parser_version = "burp-xml-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, XmlDocument):
            return 0.0
        root = document.root
        return (
            0.98
            if root.tag == "issues" and ("burpVersion" in root.attrib or root.find("issue") is not None)
            else 0.0
        )

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        root = document.root if isinstance(document, XmlDocument) else StdET.Element("issues")
        issues = root.findall("issue")
        results: list[RawResult] = []
        for index, issue in enumerate(issues):
            ctx.tick(len(issues))
            host = text(issue, "host")
            path = text(issue, "path") or ""
            url = (host or "") + path if host else None
            severity = text(issue, "severity")
            confidence = text(issue, "confidence")
            masked = False
            exchanges: list[dict[str, str | None]] = []
            for rr in issue.findall("requestresponse"):
                request_el = rr.find("request")
                req, c1 = mask_sensitive(_decode(request_el))
                res, c2 = mask_sensitive(_decode(rr.find("response")))
                masked = masked or c1 or c2
                method = request_el.get("method") if request_el is not None else None
                exchanges.append({"method": method, "request": req, "response": res})
            classifications = text(issue, "vulnerabilityClassifications") or ""
            cwes = tuple(dict.fromkeys(int(m) for m in _CWE.findall(classifications)))
            detail = plain(text(issue, "issueDetail"))
            background = plain(text(issue, "issueBackground"))
            raw: dict[str, Any] = {
                child.tag: (child.text or "").strip() for child in issue if child.tag != "requestresponse"
            }
            host_el = issue.find("host")
            raw["host_ip"] = host_el.get("ip") if host_el is not None else None
            raw["requestresponse"] = exchanges
            results.append(
                RawResult(
                    json_pointer=pointer("issues", index),
                    tool_name="Burp Suite",
                    rule_id=text(issue, "type"),
                    reported_level=severity,
                    reported_severity=SEVERITY.get((severity or "").lower(), "info"),
                    reported_confidence=CONFIDENCE.get((confidence or "").lower()),
                    message=detail or background,
                    title=text(issue, "name"),
                    finding_type="web",
                    location=SourceLocation(uri=url),
                    cwe_ids=cwes,
                    snippet=exchanges[0]["request"] if exchanges else None,
                    web=WebRef(
                        method=exchanges[0]["method"] if exchanges else None, url=url or "?", param=None
                    ),
                    tool_fingerprint=text(issue, "serialNumber"),
                    secret_masked=masked,
                    raw_json=raw,
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L2",
            tool_name="Burp Suite",
            tool_version=root.get("burpVersion"),
            results=results,
            warnings=ctx.warnings,
        )
