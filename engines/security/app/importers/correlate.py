"""Korelasi hasil mentah menjadi kandidat temuan (ADR-0019 §4).

Kandidat bukan temuan final: aplikasi desktop menerapkan keputusan cakupan, mencocokkan
fingerprint dengan temuan yang sudah ada di proyek (deduplikasi lintas impor), lalu menyimpan.

Kunci korelasi per jenis temuan:
- code / configuration : path relatif | baris awal | CWE pertama (bila ada) atau alat:aturan
- dependency           : manifest | nama paket ternormalisasi | versi | ID kerentanan kanonik
- web                  : origin URL | alat | plugin/aturan
Kunci dibuat dari field yang dinormalkan, sehingga laporan JSON dan SARIF dari alat yang sama,
atau dua alat yang melaporkan lokasi dan CWE yang sama, menghasilkan fingerprint yang sama.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Any, Literal
from urllib.parse import urlsplit

from app.importers.base import (
    CONFIDENCE_ORDER,
    SEVERITY_ORDER,
    RawResult,
    canonical_vuln_id,
    clip,
    max_severity,
    sha256_hex,
)

CorrelationRule = Literal["primary", "location_cwe", "package_vuln", "alert_instance"]

RULE_BY_TYPE: dict[str, CorrelationRule] = {
    "code": "location_cwe",
    "configuration": "location_cwe",
    "desktop_artifact": "location_cwe",
    "dependency": "package_vuln",
    "web": "alert_instance",
}


def normalize_package_name(name: str) -> str:
    """Normalisasi gaya PEP 503 (huruf kecil, `-_.` dilebur) agar "Django" dan "django" sama."""
    return re.sub(r"[-_.]+", "-", name.strip().lower())


def _origin(url: str) -> str:
    parts = urlsplit(url)
    if not parts.scheme or not parts.hostname:
        return url
    port = f":{parts.port}" if parts.port else ""
    return f"{parts.scheme.lower()}://{parts.hostname.lower()}{port}"


def _plugin(rule_id: str | None) -> str:
    """ZAP: `alertRef` "10038-1" dan `ruleId` SARIF "10038" merujuk plugin yang sama."""
    if not rule_id:
        return "?"
    head = rule_id.split("-", 1)[0]
    return head if head.isdigit() else rule_id


def correlation_key(raw: RawResult) -> str:
    loc = raw.location
    if raw.finding_type == "dependency":
        canonical = canonical_vuln_id(raw.vuln_ids) or raw.rule_id or "?"
        if raw.package is not None:
            manifest = raw.package.manifest or loc.uri or "?"
            name = normalize_package_name(raw.package.name)
            return f"dependency|{manifest}|{name}|{raw.package.version or '?'}|{canonical}"
        return f"dependency|{loc.uri or '?'}|{canonical}"
    if raw.finding_type == "web":
        url = (raw.web.url if raw.web else None) or loc.uri or "?"
        return f"web|{_origin(url)}|{raw.tool_name.lower()}|{_plugin(raw.rule_id)}"
    line = loc.start_line or 0
    if loc.uri is None:
        digest = sha256_hex((raw.message or "").encode("utf-8"))[:16]
        return f"{raw.finding_type}|?|{raw.tool_name.lower()}:{raw.rule_id or '?'}|{digest}"
    if raw.finding_type == "configuration":
        # Trivy JSON tidak memberi baris untuk temuan tingkat berkas, sedangkan SARIF-nya memakai baris 1.
        return f"configuration|{loc.uri}|{loc.start_line or 1}|{raw.tool_name.lower()}:{raw.rule_id or '?'}"
    if raw.cwe_ids:
        return f"{raw.finding_type}|{loc.uri}|{line}|cwe:{raw.cwe_ids[0]}"
    return f"{raw.finding_type}|{loc.uri}|{line}|{raw.tool_name.lower()}:{raw.rule_id or '?'}"


@dataclass(slots=True)
class Candidate:
    fingerprint: str
    key: str
    members: list[RawResult] = field(default_factory=list)

    def to_json(self) -> dict[str, Any]:
        first = self.members[0]
        cwes: list[int] = []
        vulns: list[str] = []
        tools: list[str] = []
        for raw in self.members:
            cwes.extend(c for c in raw.cwe_ids if c not in cwes)
            vulns.extend(v for v in raw.vuln_ids if v not in vulns)
            if raw.tool_name not in tools:
                tools.append(raw.tool_name)
        confidences = [r.reported_confidence for r in self.members if r.reported_confidence]
        title = _title(first, vulns)
        return {
            "fingerprint": self.fingerprint,
            "title": title,
            "description": clip(first.message, 20_000),
            "finding_type": first.finding_type,
            "cwe_ids": cwes,
            "vuln_ids": vulns,
            "raw_pointers": [r.json_pointer for r in self.members],
            "correlation_rule": "primary" if len(self.members) == 1 else RULE_BY_TYPE[first.finding_type],
            "severity": max_severity(r.reported_severity for r in self.members),
            "confidence": max(confidences, key=lambda c: CONFIDENCE_ORDER[c]) if confidences else None,
            "tools": tools,
            "location": first.location.to_json(),
            "package": first.package.to_json() if first.package else None,
            "web": first.web.to_json() if first.web else None,
        }


def _title(raw: RawResult, vulns: list[str]) -> str:
    if raw.finding_type == "dependency" and raw.package is not None:
        ident = canonical_vuln_id(vulns) or raw.rule_id or "kerentanan"
        version = f" {raw.package.version}" if raw.package.version else ""
        return clip(f"{ident} pada {raw.package.name}{version}", 500) or ident
    text = raw.title or raw.rule_id or (raw.message or "").split("\n", 1)[0] or "Temuan tanpa judul"
    return clip(text, 500) or "Temuan tanpa judul"


def correlate(results: list[RawResult]) -> list[Candidate]:
    """Mengelompokkan hasil mentah. Hasil dengan `tool_status` (disuppress/pass) tidak menjadi kandidat."""
    groups: dict[str, Candidate] = {}
    for raw in results:
        if raw.tool_status is not None:
            continue
        key = correlation_key(raw)
        cand = groups.get(key)
        if cand is None:
            cand = Candidate(fingerprint=sha256_hex(key.encode("utf-8")), key=key)
            groups[key] = cand
        cand.members.append(raw)
    ordered = list(groups.values())
    ordered.sort(key=lambda c: -SEVERITY_ORDER[max_severity(r.reported_severity for r in c.members)])
    return ordered
