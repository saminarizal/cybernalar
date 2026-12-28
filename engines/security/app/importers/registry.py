"""Registri importer dan titik masuk `parse_report` (dipakai job `import.parse`)."""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from typing import Any

from app.importers.bandit_json import BanditJsonImporter
from app.importers.base import (
    Importer,
    ImportErrorCode,
    ImportFailure,
    ParseContext,
    ParsedReport,
    load_document,
)
from app.importers.burp_xml import BurpXmlImporter
from app.importers.correlate import Candidate, correlate
from app.importers.cyclonedx_json import CycloneDxJsonImporter
from app.importers.dependency_check_json import DependencyCheckJsonImporter
from app.importers.garak_hitlog import GarakHitlogImporter
from app.importers.gitleaks_json import GitleaksJsonImporter
from app.importers.grype_json import GrypeJsonImporter
from app.importers.hadolint_json import HadolintJsonImporter
from app.importers.kics_json import KicsJsonImporter
from app.importers.modelaudit_json import ModelAuditJsonImporter
from app.importers.modelscan_json import ModelScanJsonImporter
from app.importers.nessus_xml import NessusXmlImporter
from app.importers.npm_audit_json import NpmAuditJsonImporter
from app.importers.nuclei_jsonl import NucleiJsonlImporter
from app.importers.openvas_xml import OpenvasXmlImporter
from app.importers.osv_json import OsvJsonImporter
from app.importers.pip_audit_json import PipAuditJsonImporter
from app.importers.promptfoo_json import PromptfooJsonImporter
from app.importers.resilience_json import ResilienceJsonImporter
from app.importers.sarif import SarifImporter
from app.importers.semgrep_json import SemgrepJsonImporter
from app.importers.trivy_json import TrivyJsonImporter
from app.importers.zap_json import ZapJsonImporter

IMPORTERS: tuple[Importer, ...] = (
    SarifImporter(),
    SemgrepJsonImporter(),
    BanditJsonImporter(),
    TrivyJsonImporter(),
    OsvJsonImporter(),
    ZapJsonImporter(),
    GitleaksJsonImporter(),
    GrypeJsonImporter(),
    PipAuditJsonImporter(),
    NpmAuditJsonImporter(),
    KicsJsonImporter(),
    HadolintJsonImporter(),
    ModelScanJsonImporter(),
    ModelAuditJsonImporter(),
    NucleiJsonlImporter(),
    PromptfooJsonImporter(),
    CycloneDxJsonImporter(),
    GarakHitlogImporter(),
    BurpXmlImporter(),
    NessusXmlImporter(),
    OpenvasXmlImporter(),
    DependencyCheckJsonImporter(),
    ResilienceJsonImporter(),
)
FORMAT_IDS: tuple[str, ...] = tuple(i.format_id for i in IMPORTERS)
MIN_CONFIDENCE = 0.5


@dataclass(frozen=True, slots=True)
class FormatInfo:
    format_id: str
    tool: str
    support_level: str
    produced_by: str


# Ringkasan untuk UI dan dokumentasi (docs/14). Versi alat = versi yang dipakai membuat fixture.
FORMATS: tuple[FormatInfo, ...] = (
    FormatInfo(
        "sarif-2.1.0",
        "Generic SARIF / Semgrep, Bandit, Trivy, OSV-Scanner, ZAP",
        "L1-L2",
        "--sarif / -f sarif",
    ),
    FormatInfo("semgrep-json", "Semgrep CE / Opengrep", "L3", "semgrep scan --json"),
    FormatInfo("bandit-json", "Bandit", "L3", "bandit -f json"),
    FormatInfo("trivy-json", "Trivy", "L3", "trivy fs|image --format json"),
    FormatInfo("osv-json", "OSV-Scanner v2", "L3", "osv-scanner scan --format json"),
    FormatInfo("zap-json", "ZAP by Checkmarx", "L3", "traditional-json report"),
    FormatInfo("gitleaks-json", "Gitleaks", "L3", "gitleaks dir|git --redact --report-format json"),
    FormatInfo("grype-json", "Grype", "L3", "grype <source> -o json"),
    FormatInfo("pip-audit-json", "pip-audit", "L3", "pip-audit -f json"),
    FormatInfo("npm-audit-json", "npm audit", "L3", "npm audit --json (auditReportVersion 2)"),
    FormatInfo("kics-json", "KICS", "L3", "kics scan --report-formats json"),
    FormatInfo("hadolint-json", "Hadolint", "L3", "hadolint -f json <Dockerfile>"),
    FormatInfo("modelscan-json", "ModelScan", "L3", "modelscan -p <path> -r json"),
    FormatInfo("modelaudit-json", "ModelAudit", "L3", "modelaudit scan <path> --format json"),
    FormatInfo("nuclei-jsonl", "Nuclei", "L3", "nuclei -u <url> -omit-raw -jsonl-export results.jsonl"),
    FormatInfo("promptfoo-json", "promptfoo", "L3", "promptfoo eval -o results.json (results version 3)"),
    FormatInfo("cyclonedx-json", "CycloneDX (SBOM/VDR/VEX)", "L2", "CycloneDX 1.4-1.7 JSON, vulnerabilities"),
    FormatInfo("garak-hitlog", "garak", "L2", "garak --report_prefix <name>; import <name>.hitlog.jsonl"),
    FormatInfo(
        "burp-xml", "Burp Suite Professional", "L2", "Report issues > XML (requests/responses base64)"
    ),
    FormatInfo("nessus-xml", "Nessus", "L2", "Export > Nessus (.nessus, NessusClientData_v2)"),
    FormatInfo("openvas-xml", "OpenVAS / Greenbone", "L3", "Report download, XML format"),
    FormatInfo("dependency-check-json", "OWASP Dependency-Check", "L3", "dependency-check --format JSON"),
    FormatInfo(
        "resilience-json",
        "CyberNalar resilience tester",
        "L3",
        "Resilience test (ADR-0026); produced by CyberNalar",
    ),
)


def detect(document: Any, filename: str) -> tuple[Importer, float] | None:
    scored = sorted(((imp, imp.detect(document, filename)) for imp in IMPORTERS), key=lambda x: -x[1])
    best = scored[0] if scored else None
    if best is None or best[1] < MIN_CONFIDENCE:
        return None
    return best


# Format yang sudah ada sebelum kontrak 1.3; format lain hanya boleh dipaksa lewat kontrak 1.3 ke atas.
FORMATS_BEFORE_1_3 = frozenset(
    {"sarif-2.1.0", "semgrep-json", "bandit-json", "zap-json", "trivy-json", "osv-json"}
)


def select_importer(document: Any, filename: str, expected_format: str = "auto") -> Importer:
    """Importer untuk dokumen ini; `expected_format` memaksa format tertentu (tetap diverifikasi isinya)."""
    if expected_format != "auto":
        importer = next((i for i in IMPORTERS if i.format_id == expected_format), None)
        if importer is None:
            raise ImportFailure(ImportErrorCode.UNSUPPORTED_FORMAT, f"Format {expected_format} is unknown.")
        # Laporan kosong (mis. `[]` dari Gitleaks) tidak dapat dideteksi otomatis, tetapi sah bila
        # pengguna memilih formatnya sendiri.
        accepts_empty = getattr(importer, "accepts_empty", None)
        empty_ok = callable(accepts_empty) and bool(accepts_empty(document))
        if not empty_ok and importer.detect(document, filename) < MIN_CONFIDENCE:
            raise ImportFailure(
                ImportErrorCode.UNSUPPORTED_FORMAT,
                f"The file content does not match the {expected_format} format.",
            )
        return importer
    found = detect(document, filename)
    if found is None:
        raise ImportFailure(
            ImportErrorCode.UNSUPPORTED_FORMAT,
            "Report format not recognized. Supported: " + ", ".join(FORMAT_IDS) + ".",
        )
    return found[0]


def parse_report(
    data: bytes,
    filename: str,
    ctx: ParseContext,
    expected_format: str = "auto",
) -> tuple[ParsedReport, Sequence[Candidate], str]:
    """Mem-parsing, menormalkan, dan mengorelasikan satu laporan (dipakai uji dan alat CLI).

    Mengembalikan (laporan, kandidat, parser_version).
    """
    document = load_document(data, ctx.limits)
    importer = select_importer(document, filename, expected_format)
    report = importer.parse(document, ctx)
    ctx.cancel.raise_if_cancelled()
    return report, correlate(report.results), importer.parser_version
