"""Validasi contoh kontrak IPC v1 terhadap ipc-v1.schema.json.

Contoh "valid" harus lolos; contoh "invalid" harus ditolak.
Jalankan: python contracts/ipc/v1/test_contracts.py
"""
from __future__ import annotations

import copy
import json
import sys
from pathlib import Path

from jsonschema import Draft202012Validator

HERE = Path(__file__).resolve().parent
SCHEMA = json.loads((HERE / "ipc-v1.schema.json").read_text(encoding="utf-8"))
H = "a" * 64
J = "0193e7a2-5b1c-7c3d-8e4f-0a1b2c3d4e5f"
F = "0193e7a2-5b1c-7c3d-8e4f-0a1b2c3d4e60"


def validator(defname: str) -> Draft202012Validator:
    sub = {"$schema": SCHEMA["$schema"], "$defs": SCHEMA["$defs"], "$ref": f"#/$defs/{defname}"}
    return Draft202012Validator(sub, format_checker=Draft202012Validator.FORMAT_CHECKER)


HANDSHAKE = {"cybernalar_engine": "ready", "port": 49731, "token": "x" * 43, "version": "0.2.0", "api": "v1", "contract_versions": ["1.0"]}
IMPORT_REQ = {
    "contract": "1.0", "job_id": J, "kind": "import.parse",
    "payload": {"source_path": f"imports/aa/{H}", "sha256": H, "expected_format": "auto",
                "limits": {"max_bytes": 268435456, "max_results": 200000, "max_json_depth": 64}},
}
IMPORT_RES = {
    "source": {"detected_format": "sarif-2.1.0", "support_level": "L2", "tool_name": "Semgrep", "tool_version": "1.x",
               "parser_version": "sarif-0.1", "sha256_verified": True},
    "raw_results": [{"json_pointer": "/runs/0/results/17", "rule_id": "python.sqli", "reported_level": "error",
                     "reported_severity": "high", "message": "SQLi",
                     "location": {"uri": "src/api/user.py", "start_line": 42, "start_column": 5, "end_line": 42, "end_column": 58},
                     "cwe_ids": [89], "vuln_ids": [], "raw_sha256": H, "raw_json": {"ruleId": "python.sqli"}}],
    "candidate_findings": [{"fingerprint": H, "title": "SQL injection pada parameter id", "finding_type": "code",
                            "cwe_ids": [89], "raw_pointers": ["/runs/0/results/17"], "correlation_rule": "primary"}],
    "warnings": [],
}
ANALYZE_RES = {
    "engine_version": "0.2.0",
    "items": [{"finding_id": F, "status": "completed", "label": "likely_true_positive", "score": 0.81, "calibrated": True,
               "abstained": False, "explanation_method": "shap",
               "attributions": [{"method": "shap", "rank": 1, "feature": "taint_to_sink", "weight": 0.42, "token_span": None}],
               "input_fingerprint": H}],
}
NARRATE_REMOTE = {
    "contract": "1.0", "job_id": J, "kind": "ai.narrate",
    "payload": {"provider": {"kind": "9router", "base_url": "http://vm.internal:20128/v1", "model": "router-default", "locality": "remote"},
                "consent": {"consent_id": F, "expires_at": "2027-01-20T00:00:00Z", "data_categories": ["finding_title", "cwe"]},
                "redaction_profile": "strict",
                "inputs": {"finding_title": "SQL injection", "cwe_ids": [89], "validation_status": "confirmed"}},
}
NARRATE_LOCAL = copy.deepcopy(NARRATE_REMOTE)
NARRATE_LOCAL["payload"]["provider"] = {"kind": "ollama", "base_url": "http://127.0.0.1:11434/v1", "model": "qwen3:8b", "locality": "local"}
del NARRATE_LOCAL["payload"]["consent"]
PROBLEM = {"type": "urn:cybernalar:ipc:path_outside_workspace", "title": "Path di luar workspace", "status": 400,
           "code": "path_outside_workspace", "retriable": False}


def mut(obj, path, value=None, delete=False):
    o = copy.deepcopy(obj)
    cur = o
    for k in path[:-1]:
        cur = cur[k]
    if delete:
        del cur[path[-1]]
    else:
        cur[path[-1]] = value
    return o


VALID = [
    ("handshake", HANDSHAKE), ("jobRequest", IMPORT_REQ), ("importParseResult", IMPORT_RES),
    ("aiAnalyzeResult", ANALYZE_RES), ("jobRequest", NARRATE_REMOTE), ("jobRequest", NARRATE_LOCAL),
    ("problem", PROBLEM),
    ("jobStatus", {"contract": "1.0", "job_id": J, "status": "running", "stage": "normalizing", "progress": {"done": 41, "total": None}}),
]
INVALID = [
    ("handshake bind/port di bawah 1024", "handshake", mut(HANDSHAKE, ["port"], 80)),
    ("versi kontrak 2.x di jalur v1", "jobRequest", mut(IMPORT_REQ, ["contract"], "2.0")),
    ("path absolut", "jobRequest", mut(IMPORT_REQ, ["payload", "source_path"], "/etc/passwd")),
    ("path traversal", "jobRequest", mut(IMPORT_REQ, ["payload", "source_path"], "imports/../../secret")),
    ("path drive Windows", "jobRequest", mut(IMPORT_REQ, ["payload", "source_path"], "C:/Users/x")),
    ("batas ukuran > 1 GiB", "jobRequest", mut(IMPORT_REQ, ["payload", "limits", "max_bytes"], 2**31)),
    ("field tak dikenal", "jobRequest", mut(IMPORT_REQ, ["payload", "scan_target"], "https://example.com")),
    ("hash tidak diverifikasi", "importParseResult", mut(IMPORT_RES, ["source", "sha256_verified"], False)),
    ("label tegas tanpa atribusi", "aiAnalyzeResult", mut(ANALYZE_RES, ["items", 0, "attributions"], delete=True)),
    ("label tegas dengan metode none", "aiAnalyzeResult", mut(ANALYZE_RES, ["items", 0, "explanation_method"], "none")),
    ("skor di luar 0..1", "aiAnalyzeResult", mut(ANALYZE_RES, ["items", 0, "score"], 1.3)),
    ("penyedia jarak jauh tanpa persetujuan", "jobRequest", mut(NARRATE_REMOTE, ["payload", "consent"], delete=True)),
    ("9router dicatat lokal", "jobRequest", mut(NARRATE_REMOTE, ["payload", "provider", "locality"], "local")),
    ("kunci API di body", "jobRequest", mut(NARRATE_REMOTE, ["payload", "provider", "api_key"], "sk-123")),
    ("kode error tak dikenal", "problem", mut(PROBLEM, ["code"], "oops")),
]


def main() -> int:
    Draft202012Validator.check_schema(SCHEMA)
    fails = 0
    for name, inst in VALID:
        errs = list(validator(name).iter_errors(inst))
        if errs:
            fails += 1
            print(f"GAGAL valid {name}: {errs[0].message}")
        else:
            print(f"ok  valid: {name}")
    for label, name, inst in INVALID:
        if validator(name).is_valid(inst):
            fails += 1
            print(f"GAGAL seharusnya ditolak: {label}")
        else:
            print(f"ok  ditolak: {label}")
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
