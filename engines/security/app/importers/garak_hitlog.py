"""Importer hitlog garak (`<prefix>.hitlog.jsonl`), dukungan L2, diuji dengan garak 0.18.0.

Setiap baris hitlog adalah satu percobaan yang dinilai detektor sebagai kegagalan model. Setiap hit
menjadi satu hasil mentah dengan `rule_id` = `probe:detector`; semua hit untuk probe dan detektor yang
sama pada generator yang sama berkorelasi ke satu temuan. Hitlog tidak memuat percobaan yang lulus;
ringkasan lulus/gagal ada di `report.jsonl` (entri `eval`), yang tidak diimpor.

garak tidak memberi severity atau CWE: severity diberi `medium` (severity asli kosong), CWE kosong.
Dokumentasi garak menyatakan format laporan dapat berubah antar versi minor; pin versi garak (docs/18).
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    JsonLines,
    ParseContext,
    ParsedReport,
    RawResult,
    SourceLocation,
    WebRef,
    as_dict,
    as_list,
    as_str,
    pointer,
)

_KEYS = frozenset({"probe", "detector", "attempt_id", "output", "prompt"})


def _text(value: Any) -> str | None:
    """Teks prompt/keluaran garak: string, {"text": ...}, atau {"turns": [{"content": {"text": ...}}]}."""
    if isinstance(value, str):
        return value
    node = as_dict(value)
    if (text := as_str(node.get("text"))) is not None:
        return text
    turns = [as_dict(as_dict(t).get("content")).get("text") for t in as_list(node.get("turns"))]
    joined = "\n".join(t for t in turns if isinstance(t, str))
    return joined or None


class GarakHitlogImporter:
    format_id = "garak-hitlog"
    parser_version = "garak-hitlog-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        if not isinstance(document, JsonLines) or not document.lines:
            return 0.0
        return 0.95 if _KEYS <= document.lines[0].value.keys() else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        lines = document.lines if isinstance(document, JsonLines) else ()
        results: list[RawResult] = []
        for item in lines:
            ctx.tick(len(lines))
            hit = item.value
            probe = as_str(hit.get("probe"))
            detector = as_str(hit.get("detector"))
            generator = as_str(hit.get("generator")) or "garak target"
            goal = as_str(hit.get("goal"))
            results.append(
                RawResult(
                    json_pointer=pointer(item.line - 1),
                    tool_name="garak",
                    rule_id=f"{probe}:{detector}" if probe and detector else probe or detector,
                    reported_level=None,
                    reported_severity="medium",
                    message=f"Detector {detector} flagged the output for goal: {goal}" if goal else None,
                    title=f"{probe} ({detector})" if probe else None,
                    finding_type="web",
                    location=SourceLocation(uri=generator),
                    snippet=_text(hit.get("output")),
                    web=WebRef(method=None, url=generator, param=probe),
                    raw_json=hit,
                )
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L2",
            tool_name="garak",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )
