"""Importer JSON asli Trivy (`trivy ... --format json`, SchemaVersion 2), dukungan L3.

Mencakup tiga kelas hasil: Vulnerabilities (dependensi), Misconfigurations (konfigurasi),
Secrets (kode). Trivy sudah menyensor nilai rahasia di keluarannya; importer tetap membuang
isi baris kode di sekitar rahasia dan hanya menyimpan baris penyebab yang sudah disensor.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    FindingType,
    PackageRef,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_dict,
    as_list,
    as_pos_int,
    as_str,
    cwe_list,
    iter_with_index,
    normalize_path,
    pointer,
    vuln_ids,
)

SEVERITY: dict[str, Severity] = {
    "CRITICAL": "critical",
    "HIGH": "high",
    "MEDIUM": "medium",
    "LOW": "low",
    "UNKNOWN": "info",
}

# Result.Type Trivy -> ekosistem OSV (https://ossf.github.io/osv-schema/#affectedpackage-field).
ECOSYSTEMS: dict[str, str] = {
    "pip": "PyPI",
    "pipenv": "PyPI",
    "poetry": "PyPI",
    "uv": "PyPI",
    "python-pkg": "PyPI",
    "npm": "npm",
    "yarn": "npm",
    "pnpm": "npm",
    "node-pkg": "npm",
    "nuget": "NuGet",
    "dotnet-core": "NuGet",
    "packages-props": "NuGet",
    "gomod": "Go",
    "gobinary": "Go",
    "cargo": "crates.io",
    "rust-binary": "crates.io",
    "composer": "Packagist",
    "pom": "Maven",
    "gradle": "Maven",
    "jar": "Maven",
    "bundler": "RubyGems",
    "gemspec": "RubyGems",
}


def _code_lines(cause: dict[str, Any], only_cause: bool) -> str | None:
    lines = as_list(as_dict(cause.get("Code")).get("Lines"))
    picked = [
        as_str(line.get("Content")) or ""
        for line in (as_dict(x) for x in lines)
        if not only_cause or line.get("IsCause") is True
    ]
    text = "\n".join(p for p in picked if p)
    return text or None


class TrivyJsonImporter:
    format_id = "trivy-json"
    parser_version = "trivy-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if isinstance(doc.get("SchemaVersion"), int) and ("Results" in doc or "ArtifactName" in doc):
            return 0.95
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        if doc.get("SchemaVersion") != 2:
            ctx.warnings.append(
                f"Trivy SchemaVersion {doc.get('SchemaVersion')} has not been tested; 2 is expected."
            )
        targets = as_list(doc.get("Results"))
        total = sum(
            len(as_list(as_dict(t).get(k)))
            for t in targets
            for k in ("Vulnerabilities", "Misconfigurations", "Secrets")
        )
        results: list[RawResult] = []
        for t_index, target in iter_with_index(targets):
            path, _ = normalize_path(as_str(target.get("Target")), ctx.path_bases)
            rtype = as_str(target.get("Type"))
            ecosystem = ECOSYSTEMS.get(rtype or "", rtype)
            for v_index, vuln in iter_with_index(as_list(target.get("Vulnerabilities"))):
                ctx.tick(total)
                results.append(self._vulnerability(vuln, t_index, v_index, path, ecosystem))
            for m_index, mis in iter_with_index(as_list(target.get("Misconfigurations"))):
                ctx.tick(total)
                raw = self._misconfiguration(mis, t_index, m_index, path)
                if raw is not None:
                    results.append(raw)
            for s_index, sec in iter_with_index(as_list(target.get("Secrets"))):
                ctx.tick(total)
                results.append(self._secret(sec, t_index, s_index, path))
        version = as_str(as_dict(doc.get("Trivy")).get("Version")) or as_str(doc.get("Version"))
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Trivy",
            tool_version=version,
            results=results,
            warnings=ctx.warnings,
        )

    @staticmethod
    def _vulnerability(
        vuln: dict[str, Any], t_index: int, v_index: int, path: str | None, ecosystem: str | None
    ) -> RawResult:
        vid = as_str(vuln.get("VulnerabilityID"))
        name = as_str(vuln.get("PkgName")) or as_str(vuln.get("PkgID")) or "?"
        raw_sev = as_str(vuln.get("Severity"))
        title = as_str(vuln.get("Title"))
        return RawResult(
            json_pointer=pointer("Results", t_index, "Vulnerabilities", v_index),
            tool_name="Trivy",
            rule_id=vid,
            reported_level=raw_sev,
            reported_severity=SEVERITY.get((raw_sev or "").upper(), "info"),
            message=as_str(vuln.get("Description")) or title,
            finding_type="dependency",
            title=title,
            location=SourceLocation(uri=path),
            cwe_ids=cwe_list(as_list(vuln.get("CweIDs"))),
            vuln_ids=vuln_ids([vid, *as_list(vuln.get("VendorIDs"))]),
            help_uri=as_str(vuln.get("PrimaryURL")),
            package=PackageRef(
                ecosystem=ecosystem,
                name=name,
                version=as_str(vuln.get("InstalledVersion")),
                fixed_version=as_str(vuln.get("FixedVersion")),
                manifest=path,
            ),
            raw_json=vuln,
        )

    @staticmethod
    def _misconfiguration(
        mis: dict[str, Any], t_index: int, m_index: int, path: str | None
    ) -> RawResult | None:
        status = as_str(mis.get("Status"))
        cause = as_dict(mis.get("CauseMetadata"))
        raw_sev = as_str(mis.get("Severity"))
        finding_type: FindingType = "configuration"
        return RawResult(
            json_pointer=pointer("Results", t_index, "Misconfigurations", m_index),
            tool_name="Trivy",
            rule_id=as_str(mis.get("ID")) or as_str(mis.get("AVDID")),
            reported_level=raw_sev,
            reported_severity=SEVERITY.get((raw_sev or "").upper(), "info"),
            message=as_str(mis.get("Message")) or as_str(mis.get("Description")),
            finding_type=finding_type,
            title=as_str(mis.get("Title")),
            location=SourceLocation(
                uri=path,
                start_line=as_pos_int(cause.get("StartLine")),
                end_line=as_pos_int(cause.get("EndLine")),
            ),
            snippet=_code_lines(cause, only_cause=True),
            help_uri=as_str(mis.get("PrimaryURL")),
            tool_status="pass" if status == "PASS" else None,
            raw_json=mis,
        )

    @staticmethod
    def _secret(sec: dict[str, Any], t_index: int, s_index: int, path: str | None) -> RawResult:
        raw_sev = as_str(sec.get("Severity"))
        match = as_str(sec.get("Match"))
        # Simpan hanya field deskriptif dan baris penyebab yang sudah disensor Trivy.
        raw_json = {k: v for k, v in sec.items() if k not in {"Code", "Match"}}
        raw_json["Match"] = match
        return RawResult(
            json_pointer=pointer("Results", t_index, "Secrets", s_index),
            tool_name="Trivy",
            rule_id=as_str(sec.get("RuleID")),
            reported_level=raw_sev,
            reported_severity=SEVERITY.get((raw_sev or "").upper(), "info"),
            message=as_str(sec.get("Title")),
            finding_type="code",
            title=as_str(sec.get("Title")),
            location=SourceLocation(
                uri=path, start_line=as_pos_int(sec.get("StartLine")), end_line=as_pos_int(sec.get("EndLine"))
            ),
            # CWE-798: Use of Hard-coded Credentials — dipetakan dari kelas "secret" Trivy itu sendiri.
            cwe_ids=(798,),
            snippet=match,
            secret_masked=True,
            raw_json=raw_json,
        )
