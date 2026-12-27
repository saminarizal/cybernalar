"""Uji asap pemindaian otomatis di CI (ADR-0025): pasang alat lewat ToolManager, jalankan, impor.

Hanya untuk runner CI: target kode adalah folder sampel di repo, target web adalah vulnlab-portal
yang berjalan di 127.0.0.1 pada runner yang sama. Ringkasan hasil dicetak sebagai JSON; skrip gagal
bila satu alat gagal. Angka yang dicetak adalah keluaran nyata, bukan perkiraan.

    uv run python ../../tools/scanners/smoke.py --data-dir D --workspace W --code ../../tests/sample-apps/vulnlab-portal \
        --url http://127.0.0.1:5000/ --tools opengrep,gitleaks,trivy,osv-scanner,zap,nuclei
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
import uuid
from pathlib import Path
from typing import Any

from app.core.problems import ProblemError
from app.core.workspace import Workspace
from app.importers.base import CancelToken
from app.jobs.import_job import run_import
from app.scans.runner import CODE_TOOLS, TOOL_DEPENDENCIES, run_scan
from app.tools.manager import ToolManager

LIMITS = {"max_bytes": 268_435_456, "max_results": 500_000, "max_json_depth": 64}
HELP_ARGS = {
    "opengrep": ["scan", "--help"],
    "gitleaks": ["dir", "--help"],
    "trivy": ["fs", "--help"],
    "osv-scanner": ["scan", "source", "--help"],
    "nuclei": ["-h"],
}


class Ctx:
    def __init__(self) -> None:
        self.cancel = CancelToken()
        self.stages: list[str] = []
        self.job = type("Job", (), {"job_id": str(uuid.uuid4())})()

    def stage(self, stage: str, total: int | None = None) -> None:
        self.stages.append(stage)

    def progress(self, done: int, total: int | None) -> None:
        pass


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--data-dir", required=True)
    ap.add_argument("--workspace", required=True)
    ap.add_argument("--code", required=True)
    ap.add_argument("--url", required=True)
    ap.add_argument("--tools", default="opengrep,gitleaks,trivy,osv-scanner,zap,nuclei")
    ap.add_argument("--print-help", action="store_true")
    args = ap.parse_args()

    tools = ToolManager(Path(args.data_dir))
    ws_root = Path(args.workspace).resolve()
    ws_root.mkdir(parents=True, exist_ok=True)
    workspace = Workspace(ws_root)
    selected = [t for t in args.tools.split(",") if t]
    summary: dict[str, Any] = {"platform": tools.platform, "tools": []}
    failed = False

    for tool_id in selected:
        row: dict[str, Any] = {"tool": tool_id}
        started = time.monotonic()
        try:
            deps = list(TOOL_DEPENDENCIES[tool_id]) + (["temurin-jre"] if tool_id == "zap" else [])
            for dep in tools.install_order(deps):
                tools.install(dep)
            row["install_s"] = round(time.monotonic() - started, 1)
            if args.print_help and tool_id in HELP_ARGS:
                out = subprocess.run(
                    [str(tools.resolve(tool_id)), *HELP_ARGS[tool_id]],
                    capture_output=True,
                    text=True,
                    timeout=60,
                    check=False,
                )
                print(f"=====HELP {tool_id}\n{(out.stdout or out.stderr)[:6000]}\n=====END")
            is_code = tool_id in CODE_TOOLS
            payload = {
                "tool_id": tool_id,
                "target": {"path": str(Path(args.code).resolve())} if is_code else {"url": args.url},
                "allowed_hosts": [] if is_code else ["127.0.0.1"],
                "network": {"tool_data": True, "osv_api": True, "target": not is_code},
                "limits": {"timeout_s": 1800, "max_duration_min": 2, "rate_per_s": 10},
                "output_dir": f"scans/{tool_id}-{uuid.uuid4().hex[:8]}",
            }
            ctx = Ctx()
            result, _ = run_scan(ctx, workspace, tools, payload)  # type: ignore[arg-type]
            row.update({k: result[k] for k in ("exit_code", "duration_s", "warnings")})
            row["version"] = result["tool"]["version"]
            row["outputs"] = []
            for output in result["outputs"]:
                imported, _ref = run_import(
                    ctx,
                    workspace,
                    {  # type: ignore[arg-type]
                        "source_path": output["path"],
                        "sha256": output["sha256"],
                        "expected_format": output["expected_format"],
                        "limits": LIMITS,
                        "path_bases": [payload["target"]["path"]] if is_code else [],
                    },
                )
                if imported is None:
                    imported = json.loads(workspace.resolve(_ref["path"]).read_text(encoding="utf-8"))
                row["outputs"].append(
                    {
                        "format": output["expected_format"],
                        "bytes": output["size"],
                        "raw_results": len(imported["raw_results"]),
                        "candidates": len(imported["candidate_findings"]),
                        "import_warnings": len(imported.get("warnings", [])),
                    }
                )
            if not result["outputs"] and not result["warnings"]:
                raise RuntimeError("no output and no warning")
        except (ProblemError, RuntimeError, OSError, subprocess.SubprocessError, AssertionError) as exc:
            failed = True
            row["error"] = f"{exc.__class__.__name__}: {getattr(exc, 'detail', exc)}"
            log = next(iter(sorted(ws_root.glob(f"scans/{tool_id}-*/{tool_id}.stderr.log"))), None)
            if log is not None:
                row["stderr_tail"] = log.read_text(errors="replace")[-3000:]
        summary["tools"].append(row)
        print(json.dumps(row, ensure_ascii=False), flush=True)

    print("=====SUMMARY\n" + json.dumps(summary, indent=2, ensure_ascii=False) + "\n=====END")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
