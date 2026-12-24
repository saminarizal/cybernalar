"""Importer CycloneDX JSON 1.4–1.7 (SBOM dengan `vulnerabilities`, VDR, atau VEX), dukungan L2.

Setiap pasangan (kerentanan, komponen di `affects[]`) menjadi satu hasil ketergantungan. Komponen
dicari lewat `bom-ref`; ekosistem diambil dari purl. Severity = rating tertinggi yang dilaporkan.

Pernyataan VEX (`analysis.state`, `justification`, `response`) dicatat apa adanya sebagai pernyataan
pembuat dokumen (pemasok atau alat) di pesan dan data mentah. Pernyataan itu TIDAK mengubah status
validasi analis dan tidak menyembunyikan hasil (docs/18): `not_affected` tetap tampil untuk diputuskan
analis. SBOM tanpa kerentanan tidak menghasilkan temuan; jumlah komponennya dicatat sebagai peringatan.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    PackageRef,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_dict,
    as_list,
    as_str,
    cwe_list,
    iter_with_index,
    pointer,
    vuln_ids,
)

RANK: dict[str, int] = {"critical": 5, "high": 4, "medium": 3, "low": 2, "info": 1, "none": 0, "unknown": 0}
SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "high": "high",
    "medium": "medium",
    "low": "low",
    "info": "info",
    "none": "info",
    "unknown": "info",
}
# Tipe purl ke nama ekosistem OSV yang dipakai importer lain.
PURL_ECOSYSTEM: dict[str, str] = {
    "pypi": "PyPI",
    "npm": "npm",
    "maven": "Maven",
    "golang": "Go",
    "nuget": "NuGet",
    "gem": "RubyGems",
    "cargo": "crates.io",
    "composer": "Packagist",
    "deb": "Debian",
    "apk": "Alpine",
    "rpm": "Red Hat",
}
SUPPORTED_SPECS = {"1.4", "1.5", "1.6", "1.7"}


def _ecosystem(purl: str | None) -> str | None:
    if not purl or not purl.startswith("pkg:"):
        return None
    kind = purl[4:].split("/", 1)[0].lower()
    return PURL_ECOSYSTEM.get(kind, kind or None)


def _tool_name(metadata: dict[str, Any]) -> str:
    tools = metadata.get("tools")
    # 1.5+: {"components": [...]}; 1.4: [{"vendor", "name", "version"}].
    entries = as_list(as_dict(tools).get("components")) if isinstance(tools, dict) else as_list(tools)
    names = [as_str(as_dict(t).get("name")) for t in entries]
    return next((n for n in names if n), "CycloneDX")


def _manifest(component: dict[str, Any]) -> str | None:
    for prop in (as_dict(p) for p in as_list(component.get("properties"))):
        name = as_str(prop.get("name")) or ""
        if ":location:" in name and name.endswith(":path"):
            value = as_str(prop.get("value"))
            return value.lstrip("/") if value else None
    return None


def _severity(vuln: dict[str, Any]) -> tuple[str | None, Severity]:
    best: str | None = None
    for rating in (as_dict(r) for r in as_list(vuln.get("ratings"))):
        sev = (as_str(rating.get("severity")) or "").lower()
        if sev in RANK and (best is None or RANK[sev] > RANK[best]):
            best = sev
    return best, SEVERITY.get(best or "", "info")


class CycloneDxJsonImporter:
    format_id = "cyclonedx-json"
    parser_version = "cyclonedx-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if doc.get("bomFormat") == "CycloneDX" and as_str(doc.get("specVersion")) in SUPPORTED_SPECS:
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        components: dict[str, dict[str, Any]] = {}
        stack = list(as_list(doc.get("components")))
        while stack:
            node = as_dict(stack.pop())
            if node_ref := as_str(node.get("bom-ref")):
                components[node_ref] = node
            stack.extend(as_list(node.get("components")))
        tool = _tool_name(as_dict(doc.get("metadata")))
        vulns = as_list(doc.get("vulnerabilities"))
        total = sum(max(1, len(as_list(as_dict(v).get("affects")))) for v in vulns)
        results: list[RawResult] = []
        unresolved = 0
        for v_index, vuln in iter_with_index(vulns):
            vid = as_str(vuln.get("id"))
            reported, severity = _severity(vuln)
            analysis = as_dict(vuln.get("analysis"))
            state = as_str(analysis.get("state"))
            statement = None
            if state:
                parts = [state, as_str(analysis.get("justification"))]
                statement = "VEX statement in the document: " + " / ".join(p for p in parts if p)
            description = as_str(vuln.get("description")) or as_str(vuln.get("detail"))
            message = " ".join(x for x in (description, statement) if x) or None
            ids = [vid, *(as_dict(r).get("id") for r in as_list(vuln.get("references")))]
            affects = as_list(vuln.get("affects")) or [{}]
            for a_index, affect in enumerate(affects):
                ctx.tick(total)
                ref = as_str(as_dict(affect).get("ref"))
                found = components.get(ref or "")
                unresolved += int(found is None)
                comp: dict[str, Any] = found or {}
                purl = as_str(comp.get("purl"))
                manifest = _manifest(comp)
                recommendation = as_str(vuln.get("recommendation"))
                results.append(
                    RawResult(
                        json_pointer=pointer("vulnerabilities", v_index, "affects", a_index),
                        tool_name=tool,
                        rule_id=vid,
                        reported_level=reported,
                        reported_severity=severity,
                        message=message,
                        finding_type="dependency",
                        location=SourceLocation(uri=manifest),
                        cwe_ids=cwe_list(as_list(vuln.get("cwes"))),
                        vuln_ids=vuln_ids(ids),
                        help_uri=as_str(as_dict(vuln.get("source")).get("url")),
                        package=PackageRef(
                            ecosystem=_ecosystem(purl),
                            name=as_str(comp.get("name")) or ref or "?",
                            version=as_str(comp.get("version")),
                            fixed_version=None,
                            manifest=manifest,
                        ),
                        raw_json={
                            **vuln,
                            "affects": [affect],
                            "component": {k: comp.get(k) for k in ("bom-ref", "name", "version", "purl")},
                            "recommendation": recommendation,
                        },
                    )
                )
        if not vulns:
            ctx.warnings.append(
                f"The SBOM lists {len(components)} components and no vulnerabilities; "
                "nothing to import as findings."
            )
        if unresolved:
            ctx.warnings.append(f"{unresolved} affected references do not match a component bom-ref.")
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L2",
            tool_name=tool,
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
