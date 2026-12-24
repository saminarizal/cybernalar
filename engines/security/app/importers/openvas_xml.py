"""Importer laporan XML OpenVAS/Greenbone (format laporan XML GMP), dukungan L3.

Diuji dengan pemindaian sendiri (gvmd 26.48.0) terhadap vulnlab-portal di CI dan dengan contoh publik
DefectDojo.

Setiap `results/result` menjadi satu temuan layanan dengan lokasi `proto://host:port`. Severity dari
`threat` (High/Medium/Low/Log); bila kosong, dari skor `severity`. CVE dari `nvt/refs/ref[@type=cve]`.
Hasil dengan threat `False Positive` (ditandai di Greenbone) disimpan dengan status alat `suppressed`.
"""

from __future__ import annotations

import xml.etree.ElementTree as StdET
from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    WebRef,
    XmlDocument,
    cwe_list,
    parse_score,
    pointer,
    severity_from_score,
    vuln_ids,
)
from app.importers.xml_util import host_url, text

TRANSPORTS = frozenset({"tcp", "udp", "icmp", "sctp"})
THREAT: dict[str, Severity] = {
    "high": "high",
    "medium": "medium",
    "low": "low",
    "log": "info",
    "debug": "info",
}


def _results(root: StdET.Element) -> list[StdET.Element]:
    return root.findall(".//results/result")


def _tags(value: str | None) -> dict[str, str]:
    out: dict[str, str] = {}
    for part in (value or "").split("|"):
        key, sep, val = part.partition("=")
        if sep:
            out[key.strip()] = val.strip()
    return out


class OpenvasXmlImporter:
    format_id = "openvas-xml"
    parser_version = "openvas-xml-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, XmlDocument):
            return 0.0
        root = document.root
        if root.tag not in {"report", "get_reports_response"}:
            return 0.0
        first = next(iter(_results(root)), None)
        if first is not None:
            return 0.95 if first.find("nvt") is not None else 0.0
        return 0.6 if root.find(".//results") is not None else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        root = document.root if isinstance(document, XmlDocument) else StdET.Element("report")
        items = _results(root)
        results: list[RawResult] = []
        for index, item in enumerate(items):
            ctx.tick(len(items))
            nvt = item.find("nvt")
            host = text(item, "host")
            port_text = text(item, "port") or ""
            port, _, proto = port_text.partition("/")
            # "general/CPE-T", "general/HOST-T": port semu OpenVAS untuk temuan tingkat host.
            transport = proto.lower() if proto.lower() in TRANSPORTS else "tcp"
            url = host_url(host, port or None, transport)
            threat = text(item, "threat")
            score = parse_score(text(item, "severity"))
            if threat and threat.lower() in THREAT:
                severity: Severity = THREAT[threat.lower()]
            elif score is not None:
                severity = severity_from_score(score)
            else:
                severity = "info"
            refs = nvt.findall("refs/ref") if nvt is not None else []
            tags = _tags(text(nvt, "tags"))
            name = text(nvt, "name") or text(item, "name")
            message = " ".join(x for x in (tags.get("summary"), tags.get("insight"), tags.get("impact")) if x)
            raw: dict[str, Any] = {
                "id": item.get("id"),
                "host": host,
                "hostname": text(item, "host/hostname"),
                "port": port_text,
                "threat": threat,
                "severity": text(item, "severity"),
                "qod": text(item, "qod/value"),
                "description": text(item, "description"),
                "nvt": {
                    "oid": nvt.get("oid") if nvt is not None else None,
                    "name": name,
                    "family": text(nvt, "family"),
                    "cvss_base": text(nvt, "cvss_base"),
                    "tags": tags,
                    "solution": text(nvt, "solution"),
                    "refs": [dict(r.attrib) for r in refs],
                },
            }
            results.append(
                RawResult(
                    json_pointer=pointer("results", index),
                    tool_name="OpenVAS",
                    rule_id=(nvt.get("oid") if nvt is not None else None) or name,
                    reported_level=threat or text(item, "severity"),
                    reported_severity=severity,
                    message=message or name,
                    title=name,
                    finding_type="web",
                    location=SourceLocation(uri=url),
                    cwe_ids=cwe_list([r.get("id") for r in refs if (r.get("type") or "").lower() == "cwe"]),
                    vuln_ids=vuln_ids([r.get("id") for r in refs if (r.get("type") or "").lower() == "cve"]),
                    snippet=text(item, "description"),
                    web=WebRef(method=None, url=url or "?", param=port_text or None),
                    tool_status="suppressed" if (threat or "").lower() == "false positive" else None,
                    raw_json=raw,
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="OpenVAS",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
