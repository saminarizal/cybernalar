"""Importer JSON asli Hadolint (`hadolint -f json`), dukungan L3.

Level Hadolint dipetakan sama seperti keluaran SARIF Hadolint (error, warning, note), sehingga
hasil impor JSON dan SARIF dari alat ini konsisten. Bila Hadolint membaca dari stdin, nama berkas
ditulis `-`; lokasi berkas lalu dikosongkan dan diberi peringatan.
"""

from __future__ import annotations

import re
from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_list,
    as_pos_int,
    as_str,
    iter_with_index,
    mask_config_secrets,
    normalize_path,
    pointer,
)

SEVERITY: dict[str, Severity] = {"error": "high", "warning": "medium", "info": "low", "style": "low"}
_CODE = re.compile(r"^(DL|SC)\d{4}$")


class HadolintJsonImporter:
    format_id = "hadolint-json"
    parser_version = "hadolint-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, list):
            return 0.0
        first = next((r for r in document if isinstance(r, dict)), None)
        if first is None:
            return 0.0
        keys = {"code", "level", "line", "message", "file"}
        return 0.95 if keys <= first.keys() and _CODE.match(str(first.get("code"))) else 0.0

    def accepts_empty(self, document: Any) -> bool:
        return isinstance(document, list) and not document

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        items = as_list(document)
        results: list[RawResult] = []
        stdin = 0
        for index, item in iter_with_index(items):
            ctx.tick(len(items))
            raw_file = as_str(item.get("file"))
            if raw_file == "-":
                stdin += 1
                raw_file = None
            path, _ = normalize_path(raw_file, ctx.path_bases)
            code = as_str(item.get("code"))
            level = as_str(item.get("level"))
            message, masked = mask_config_secrets(as_str(item.get("message")))
            prefix = "https://github.com/hadolint/hadolint/wiki/" if code and code.startswith("DL") else None
            results.append(
                RawResult(
                    json_pointer=pointer(index),
                    tool_name="Hadolint",
                    rule_id=code,
                    reported_level=level,
                    reported_severity=SEVERITY.get((level or "").lower(), "info"),
                    message=message,
                    finding_type="configuration",
                    location=SourceLocation(
                        uri=path,
                        start_line=as_pos_int(item.get("line")),
                        start_column=as_pos_int(item.get("column")),
                    ),
                    help_uri=f"{prefix}{code}" if prefix else None,
                    secret_masked=masked,
                    raw_json={**item, "message": message},
                )
            )
        if stdin:
            ctx.warnings.append(
                f"{stdin} results were read from stdin, so the Dockerfile name is unknown; "
                "run hadolint with the file path to keep locations."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Hadolint",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
