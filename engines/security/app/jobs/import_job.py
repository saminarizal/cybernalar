"""Pekerja job `import.parse`: baca berkas dari workspace, verifikasi hash, parsing, korelasi."""

from __future__ import annotations

import hashlib
import json
import os
from typing import Any

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.importers.base import ImportErrorCode, ImportFailure, Limits, ParseContext, load_document
from app.importers.correlate import correlate
from app.importers.registry import select_importer
from app.jobs.store import JobContext

INLINE_RESULT_LIMIT = 8 * 1024 * 1024

_FAILURE_CODES: dict[ImportErrorCode, tuple[ProblemCode, int]] = {
    ImportErrorCode.TOO_LARGE: (ProblemCode.TOO_LARGE, 413),
    ImportErrorCode.UNSUPPORTED_FORMAT: (ProblemCode.UNSUPPORTED_FORMAT, 415),
    ImportErrorCode.SCHEMA_INVALID: (ProblemCode.SCHEMA_INVALID, 422),
    ImportErrorCode.CANCELLED: (ProblemCode.CANCELLED, 499),
    ImportErrorCode.TIMEOUT: (ProblemCode.TIMEOUT, 504),
}


def run_import(
    ctx: JobContext, workspace: Workspace, payload: dict[str, Any]
) -> tuple[dict[str, Any] | None, dict[str, Any] | None]:
    limits_raw = payload["limits"]
    limits = Limits(
        max_bytes=int(limits_raw["max_bytes"]),
        max_results=int(limits_raw["max_results"]),
        max_json_depth=int(limits_raw["max_json_depth"]),
    )
    try:
        ctx.stage("reading")
        path = workspace.resolve(str(payload["source_path"]))
        if not path.is_file():
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, "Source file not found in the workspace.")
        size = os.path.getsize(path)
        if size > limits.max_bytes:
            raise ProblemError(
                ProblemCode.TOO_LARGE, 413, f"File size exceeds the limit of {limits.max_bytes} bytes."
            )
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != payload["sha256"]:
            raise ProblemError(
                ProblemCode.HASH_MISMATCH,
                409,
                "The file content changed after it was copied to the workspace.",
            )

        ctx.stage("validating")
        pctx = ParseContext(
            limits=limits,
            cancel=ctx.cancel,
            progress=ctx.progress,
            path_bases=tuple(str(b) for b in payload.get("path_bases", []) if isinstance(b, str)),
        )
        document = load_document(data, limits)
        importer = select_importer(document, path.name, str(payload.get("expected_format", "auto")))

        ctx.stage("normalizing")
        report = importer.parse(document, pctx)

        ctx.stage("correlating", total=len(report.results))
        candidates = correlate(report.results)
        ctx.cancel.raise_if_cancelled()
    except ImportFailure as exc:
        code, status = _FAILURE_CODES[exc.code]
        raise ProblemError(code, status, exc.detail) from exc

    result = {
        "source": {
            "detected_format": report.detected_format,
            "support_level": report.support_level,
            "tool_name": report.tool_name,
            "tool_version": report.tool_version,
            "parser_version": importer.parser_version,
            "sha256_verified": True,
        },
        "raw_results": [r.to_json() for r in report.results],
        "candidate_findings": [c.to_json() for c in candidates],
        "warnings": report.warnings,
    }
    encoded = json.dumps(result, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    if len(encoded) <= INLINE_RESULT_LIMIT:
        return result, None
    out_dir = workspace.resolve("tmp/jobs")
    out_dir.mkdir(parents=True, exist_ok=True)
    out = out_dir / f"{ctx.job.job_id}.json"
    out.write_bytes(encoded)
    return None, {
        "path": workspace.relative(out),
        "sha256": hashlib.sha256(encoded).hexdigest(),
        "size_bytes": len(encoded),
    }
