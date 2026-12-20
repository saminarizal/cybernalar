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
    load_json,
)
from app.importers.correlate import Candidate, correlate
from app.importers.osv_json import OsvJsonImporter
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
        "SARIF generik / Semgrep, Bandit, Trivy, OSV-Scanner, ZAP",
        "L1-L2",
        "--sarif / -f sarif",
    ),
    FormatInfo("semgrep-json", "Semgrep CE / Opengrep", "L3", "semgrep scan --json"),
    FormatInfo("bandit-json", "Bandit", "L3", "bandit -f json"),
    FormatInfo("trivy-json", "Trivy", "L3", "trivy fs|image --format json"),
    FormatInfo("osv-json", "OSV-Scanner v2", "L3", "osv-scanner scan --format json"),
    FormatInfo("zap-json", "ZAP by Checkmarx", "L3", "laporan traditional-json"),
)


def detect(document: Any, filename: str) -> tuple[Importer, float] | None:
    scored = sorted(((imp, imp.detect(document, filename)) for imp in IMPORTERS), key=lambda x: -x[1])
    best = scored[0] if scored else None
    if best is None or best[1] < MIN_CONFIDENCE:
        return None
    return best


def select_importer(document: Any, filename: str, expected_format: str = "auto") -> Importer:
    """Importer untuk dokumen ini; `expected_format` memaksa format tertentu (tetap diverifikasi isinya)."""
    if expected_format != "auto":
        importer = next((i for i in IMPORTERS if i.format_id == expected_format), None)
        if importer is None:
            raise ImportFailure(
                ImportErrorCode.UNSUPPORTED_FORMAT, f"Format {expected_format} tidak dikenal."
            )
        if importer.detect(document, filename) < MIN_CONFIDENCE:
            raise ImportFailure(
                ImportErrorCode.UNSUPPORTED_FORMAT,
                f"Isi berkas tidak cocok dengan format {expected_format}.",
            )
        return importer
    found = detect(document, filename)
    if found is None:
        raise ImportFailure(
            ImportErrorCode.UNSUPPORTED_FORMAT,
            "Format laporan tidak dikenali. Didukung: " + ", ".join(FORMAT_IDS) + ".",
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
    document = load_json(data, ctx.limits)
    importer = select_importer(document, filename, expected_format)
    report = importer.parse(document, ctx)
    ctx.cancel.raise_if_cancelled()
    return report, correlate(report.results), importer.parser_version
