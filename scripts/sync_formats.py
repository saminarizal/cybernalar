"""Menyelaraskan daftar format impor dengan registri engine (sumber tunggal: engines/security/app/importers/registry.py).

Yang diselaraskan:
  1. contracts/ipc/v1/ipc-v1.schema.json  — enum `expected_format` dan `detected_format`
  2. db/migrations/0007_resilience_format.sql — CHECK detected_format (lewat scripts/db/gen_0007_resilience_format.py; migrasi 0005 sudah dirilis dan tidak diubah)
Yang hanya diperiksa (ditulis tangan karena memuat label untuk pengguna):
  3. src/CyberNalar.Domain/Imports/ImportFormats.cs — ID format harus sama persis dengan registri
  4. engines/security/app/tools/catalog.py — setiap format alat harus punya importer (dicek juga oleh pytest)

Pemakaian: python3 scripts/sync_formats.py [--check]
  --check: tidak menulis apa pun; keluar 1 bila ada yang berbeda (dipakai CI).
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engines" / "security"))
from app.importers.registry import FORMATS  # noqa: E402
from app.tools.catalog import TOOLS  # noqa: E402

SCHEMA = ROOT / "contracts" / "ipc" / "v1" / "ipc-v1.schema.json"
MIGRATION = ROOT / "db" / "migrations" / "0007_resilience_format.sql"
DOTNET = ROOT / "src" / "CyberNalar.Domain" / "Imports" / "ImportFormats.cs"


def schema_text(ids: list[str]) -> str:
    data = json.loads(SCHEMA.read_text(encoding="utf-8"))

    def walk(node: object) -> None:
        if isinstance(node, dict):
            for key, value in node.items():
                if key == "expected_format" and isinstance(value, dict) and "enum" in value:
                    value["enum"] = ["auto", *ids]
                elif key == "detected_format" and isinstance(value, dict) and "enum" in value:
                    value["enum"] = [*ids, "unknown"]
                else:
                    walk(value)
        elif isinstance(node, list):
            for item in node:
                walk(item)

    walk(data)
    return json.dumps(data, indent=2, ensure_ascii=False) + "\n"


def migration_formats() -> list[str]:
    match = re.search(r"CHECK \(detected_format IN \(([^)]*)\)\)", MIGRATION.read_text(encoding="utf-8"))
    return [v.strip().strip("'") for v in match.group(1).split(",")] if match else []


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    check = ap.parse_args().check
    ids = [f.format_id for f in FORMATS]
    problems: list[str] = []

    wanted_schema = schema_text(ids)
    if SCHEMA.read_text(encoding="utf-8") != wanted_schema:
        if check:
            problems.append(f"{SCHEMA.relative_to(ROOT)}: enum format tidak sama dengan registri")
        else:
            SCHEMA.write_text(wanted_schema, encoding="utf-8")
            print(f"diperbarui: {SCHEMA.relative_to(ROOT)}")

    if migration_formats() != [*ids, "unknown"]:
        if check:
            problems.append(f"{MIGRATION.relative_to(ROOT)}: CHECK detected_format tidak sama dengan registri")
        else:
            subprocess.run([sys.executable, str(ROOT / "scripts" / "db" / "gen_0007_resilience_format.py")], check=True)

    dotnet_ids = re.findall(r'new\("([a-z0-9.-]+)", "', DOTNET.read_text(encoding="utf-8"))
    if dotnet_ids != ids:
        missing = sorted(set(ids) - set(dotnet_ids))
        extra = sorted(set(dotnet_ids) - set(ids))
        problems.append(
            f"{DOTNET.relative_to(ROOT)}: urutan/isi berbeda dari registri (kurang {missing}, lebih {extra}); sunting manual"
        )

    unknown = sorted({f for t in TOOLS for f in t.import_formats} - set(ids))
    if unknown:
        problems.append(f"engines/security/app/tools/catalog.py: format tanpa importer {unknown}")

    for problem in problems:
        print(f"BEDA: {problem}", file=sys.stderr)
    if not problems:
        print(f"{len(ids)} format selaras (registri, skema, migrasi 0007, .NET, katalog alat)")
    return 1 if problems else 0


if __name__ == "__main__":
    raise SystemExit(main())
