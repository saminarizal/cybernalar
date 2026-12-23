"""Importer JSON asli Gitleaks (`gitleaks dir|git --report-format json`), dukungan L3.

Laporan Gitleaks tanpa `--redact` memuat nilai rahasia di `Secret`, `Match`, dan `Line`. Importer
menyamarkan nilai itu di semua field sebelum hasil meninggalkan engine (docs/04 §2), jadi CyberNalar
tidak pernah menyimpan rahasia, dengan atau tanpa `--redact`.

Gitleaks tidak melaporkan severity. Hasil diberi `medium`, sama dengan level bawaan SARIF (`warning`)
yang dipakai bila laporan SARIF Gitleaks diimpor; field severity asli dibiarkan kosong.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    SourceLocation,
    as_dict,
    as_list,
    as_pos_int,
    as_str,
    iter_with_index,
    mask_in_text,
    normalize_path,
    pointer,
)

# Penanda yang ditulis Gitleaks untuk `--redact` (redaksi penuh) atau `--redact=N` (sebagian).
REDACTED = "REDACTED"
_REQUIRED = frozenset({"RuleID", "File", "StartLine", "Secret"})
_SECRET_FIELDS = ("Secret", "Match", "Line")


def _mask_secret_fields(item: dict[str, Any]) -> tuple[dict[str, Any], bool]:
    """Salinan item dengan nilai rahasia disamarkan di `Secret`, `Match`, dan `Line`."""
    raw = dict(item)
    secret = as_str(item.get("Secret"))
    if secret is None or REDACTED in secret:
        return raw, secret is not None
    for key in _SECRET_FIELDS:
        value = item.get(key)
        if isinstance(value, str):
            raw[key] = mask_in_text(value, secret)
    return raw, True


class GitleaksJsonImporter:
    format_id = "gitleaks-json"
    parser_version = "gitleaks-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, list):
            return 0.0
        first = next((r for r in document if isinstance(r, dict)), None)
        if first is None:
            return 0.0
        return 0.95 if _REQUIRED <= first.keys() and "Fingerprint" in first else 0.0

    def accepts_empty(self, document: Any) -> bool:
        """`[]` adalah laporan Gitleaks tanpa temuan, sah bila format dipilih pengguna."""
        return isinstance(document, list) and not document

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        items = as_list(document)
        results: list[RawResult] = []
        for index, item in iter_with_index(items):
            ctx.tick(len(items))
            raw_json, masked = _mask_secret_fields(item)
            path, _ = normalize_path(as_str(item.get("File")), ctx.path_bases)
            rule_id = as_str(item.get("RuleID"))
            description = as_str(item.get("Description"))
            commit = as_str(item.get("Commit"))
            message = description
            if commit:
                message = f"{description or rule_id} (commit {commit[:12]})"
            results.append(
                RawResult(
                    json_pointer=pointer(index),
                    tool_name="Gitleaks",
                    rule_id=rule_id,
                    reported_level=None,
                    reported_severity="medium",
                    message=message,
                    finding_type="code",
                    title=description,
                    location=SourceLocation(
                        uri=path,
                        start_line=as_pos_int(item.get("StartLine")),
                        start_column=as_pos_int(item.get("StartColumn")),
                        end_line=as_pos_int(item.get("EndLine")),
                        end_column=as_pos_int(item.get("EndColumn")),
                    ),
                    # CWE-798: Use of Hard-coded Credentials, dari kelas alat (pemindai rahasia).
                    cwe_ids=(798,),
                    snippet=as_str(raw_json.get("Match")),
                    help_uri=as_str(as_dict(item).get("Link")),
                    secret_masked=masked,
                    raw_json=raw_json,
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Gitleaks",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
