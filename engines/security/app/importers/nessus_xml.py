"""Importer berkas `.nessus` (NessusClientData_v2), dukungan L2.

Diuji dengan contoh publik dari suite uji DefectDojo (BSD-3-Clause), bukan pemindaian CyberNalar sendiri:
Nessus Essentials memerlukan kode aktivasi akun Tenable. Setiap ReportItem menjadi satu temuan layanan
dengan lokasi `proto://host:port` (port 0 = tingkat host), sehingga aturan cakupan berbasis host berlaku.
Severity Nessus 0–4 dipetakan apa adanya; plugin informasi (severity 0) tetap diimpor sebagai info.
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
    mask_config_secrets,
    pointer,
    vuln_ids,
)
from app.importers.xml_util import host_url, text

SEVERITY: dict[str, Severity] = {"0": "info", "1": "low", "2": "medium", "3": "high", "4": "critical"}
_MULTI = ("cve", "cwe", "see_also", "xref", "bid")


class NessusXmlImporter:
    format_id = "nessus-xml"
    parser_version = "nessus-xml-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if isinstance(document, XmlDocument) and document.root.tag == "NessusClientData_v2":
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        root = document.root if isinstance(document, XmlDocument) else StdET.Element("NessusClientData_v2")
        hosts = root.findall("Report/ReportHost")
        total = sum(len(h.findall("ReportItem")) for h in hosts)
        results: list[RawResult] = []
        for h_index, host in enumerate(hosts):
            props = {t.get("name"): (t.text or "").strip() for t in host.findall("HostProperties/tag")}
            name = host.get("name") or props.get("host-ip")
            for i_index, item in enumerate(host.findall("ReportItem")):
                ctx.tick(total)
                attrs = dict(item.attrib)
                severity = attrs.get("severity")
                url = host_url(name, attrs.get("port"), attrs.get("protocol"))
                fields: dict[str, Any] = {k: v for k, v in attrs.items()}
                for child in item:
                    if child.tag in _MULTI:
                        fields.setdefault(child.tag, []).append((child.text or "").strip())
                    else:
                        fields[child.tag] = (child.text or "").strip()
                output, masked = mask_config_secrets(text(item, "plugin_output"))
                fields["plugin_output"] = output
                fields["host"] = {
                    "name": name,
                    "host-ip": props.get("host-ip"),
                    "host-fqdn": props.get("host-fqdn"),
                }
                synopsis = text(item, "synopsis")
                description = text(item, "description")
                results.append(
                    RawResult(
                        json_pointer=pointer("Report", "ReportHost", h_index, "ReportItem", i_index),
                        tool_name="Nessus",
                        rule_id=attrs.get("pluginID"),
                        reported_level=text(item, "risk_factor") or severity,
                        reported_severity=SEVERITY.get(severity or "", "info"),
                        message=" ".join(x for x in (synopsis, description) if x) or None,
                        title=attrs.get("pluginName"),
                        finding_type="web",
                        location=SourceLocation(uri=url),
                        cwe_ids=cwe_list(fields.get("cwe", [])),
                        vuln_ids=vuln_ids(fields.get("cve", [])),
                        snippet=output,
                        help_uri=(fields.get("see_also") or [None])[0],
                        web=WebRef(method=None, url=url or "?", param=attrs.get("svc_name")),
                        secret_masked=masked,
                        raw_json=fields,
                    )
                )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L2",
            tool_name="Nessus",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
