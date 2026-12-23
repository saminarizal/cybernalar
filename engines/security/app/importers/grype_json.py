"""Importer JSON asli Grype (`grype <sumber> -o json`), dukungan L3.

Setiap `matches[]` menjadi satu hasil mentah ketergantungan. ID kerentanan utama dan
`relatedVulnerabilities[].id` (mis. GHSA beserta CVE-nya) dibawa sebagai `vuln_ids` agar berkorelasi
dengan Trivy dan OSV-Scanner. Severity asli Grype disimpan apa adanya di `reported_level`; KEV, EPSS,
CVSS, dan skor `risk` tetap tersedia di `raw_json` tanpa diubah.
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
    normalize_path,
    pointer,
    vuln_ids,
)

SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "high": "high",
    "medium": "medium",
    "low": "low",
    # Grype memakai "Negligible" dan "Unknown" untuk kerentanan tanpa dampak berarti atau tanpa skor.
    "negligible": "info",
    "unknown": "info",
}

# Tipe artefak Syft/Grype ke nama ekosistem OSV yang dipakai importer lain.
ECOSYSTEMS: dict[str, str] = {
    "python": "PyPI",
    "npm": "npm",
    "java-archive": "Maven",
    "go-module": "Go",
    "rust-crate": "crates.io",
    "gem": "RubyGems",
    "dotnet": "NuGet",
    "php-composer": "Packagist",
    "deb": "Debian",
    "apk": "Alpine",
    "rpm": "Red Hat",
}

# Biner yang dibangun dengan `go install` menulis nilai ini sebagai versi.
_NO_VERSION = {"[not provided]", "", "dev"}


def _manifest(
    artifact: dict[str, Any], source_type: str | None, ctx: ParseContext
) -> tuple[str | None, bool]:
    locations = [as_dict(loc) for loc in as_list(artifact.get("locations"))]
    raw_path = as_str(locations[0].get("path")) if locations else None
    if raw_path and source_type == "directory":
        # Untuk sumber `dir:`, Grype menulis path relatif terhadap target dengan garis miring di depan.
        raw_path = raw_path.lstrip("/")
    return normalize_path(raw_path, ctx.path_bases)


class GrypeJsonImporter:
    format_id = "grype-json"
    parser_version = "grype-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        descriptor = as_dict(doc.get("descriptor"))
        if as_str(descriptor.get("name")) == "grype" and isinstance(doc.get("matches"), list):
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        source_type = as_str(as_dict(doc.get("source")).get("type"))
        matches = as_list(doc.get("matches"))
        results: list[RawResult] = []
        absolute = 0
        for index, match in iter_with_index(matches):
            ctx.tick(len(matches))
            vuln = as_dict(match.get("vulnerability"))
            artifact = as_dict(match.get("artifact"))
            related = [as_dict(r) for r in as_list(match.get("relatedVulnerabilities"))]
            vid = as_str(vuln.get("id"))
            reported = as_str(vuln.get("severity"))
            path, is_abs = _manifest(artifact, source_type, ctx)
            absolute += int(is_abs)
            fix = as_dict(vuln.get("fix"))
            fixed = as_list(fix.get("versions"))
            artifact_type = as_str(artifact.get("type")) or ""
            results.append(
                RawResult(
                    json_pointer=pointer("matches", index),
                    tool_name="Grype",
                    rule_id=vid,
                    reported_level=reported,
                    reported_severity=SEVERITY.get((reported or "").lower(), "info"),
                    message=as_str(vuln.get("description"))
                    or next((d for r in related if (d := as_str(r.get("description")))), None),
                    finding_type="dependency",
                    location=SourceLocation(uri=path),
                    cwe_ids=cwe_list([as_dict(c).get("cwe") for c in as_list(vuln.get("cwes"))]),
                    vuln_ids=vuln_ids([vid, *(r.get("id") for r in related)]),
                    help_uri=as_str(vuln.get("dataSource")),
                    package=PackageRef(
                        ecosystem=ECOSYSTEMS.get(artifact_type, artifact_type or None),
                        name=as_str(artifact.get("name")) or "?",
                        version=as_str(artifact.get("version")),
                        fixed_version=as_str(fixed[0]) if fixed and fix.get("state") == "fixed" else None,
                        manifest=path,
                    ),
                    raw_json=match,
                )
            )
        if absolute:
            ctx.warnings.append(
                f"{absolute} packages use absolute paths; "
                "set the project root on the asset so paths are normalized."
            )
        version = as_str(as_dict(doc.get("descriptor")).get("version"))
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Grype",
            tool_version=None if version in _NO_VERSION else version,
            results=results,
            warnings=ctx.warnings,
        )
