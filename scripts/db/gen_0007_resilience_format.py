"""Membuat db/migrations/0007_resilience_format.sql dari skema 0006 dan registri importer engine.

Menambahkan format `resilience-json` (ADR-0026) ke CHECK assessment_sources.detected_format.
SQLite tidak dapat mengubah CHECK, jadi tabel dibangun ulang (prosedur 12 langkah, seperti 0005).
Kolom, indeks, trigger, dan view disalin dari skema 0006 apa adanya; hanya daftar format yang berubah.
Pemakaian: python3 scripts/db/gen_0007_resilience_format.py
"""

from __future__ import annotations

import re
import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "engines" / "security"))
from app.importers.registry import FORMATS  # noqa: E402

OUT = ROOT / "db" / "migrations" / "0007_resilience_format.sql"


def main() -> None:
    con = sqlite3.connect(":memory:")
    for path in sorted((ROOT / "db" / "migrations").glob("000[1-6]_*.sql")):
        con.execute("PRAGMA foreign_keys=OFF")
        con.executescript("BEGIN;" + path.read_text(encoding="utf-8") + "\nCOMMIT;")

    def sql(name: str) -> str:
        return str(con.execute("SELECT sql FROM sqlite_master WHERE name = ?", (name,)).fetchone()[0])

    table = sql("assessment_sources")
    old = re.search(r"CHECK \(detected_format IN \([^)]*\)\)", table)
    assert old is not None, "CHECK detected_format tidak ditemukan"
    ids = [f.format_id for f in FORMATS] + ["unknown"]
    new = "CHECK (detected_format IN (" + ",".join(f"'{i}'" for i in ids) + "))"
    assert "'resilience-json'" in new, "resilience-json belum terdaftar di FORMATS"
    table_new = table.replace(old.group(0), new).replace(
        'CREATE TABLE "assessment_sources"', "CREATE TABLE assessment_sources_new", 1
    )
    if "assessment_sources_new" not in table_new:
        table_new = table_new.replace("CREATE TABLE assessment_sources", "CREATE TABLE assessment_sources_new", 1)
    cols = ", ".join(r[1] for r in con.execute("PRAGMA table_info(assessment_sources)"))
    indexes = ";\n".join(
        sql(n) for n in ("ix_assessment_sources_sha", "ux_sources_active_file", "ix_assessment_sources_assessment")
    )
    triggers = ";\n".join(sql(n) for n in ("trg_sources_immutable", "trg_sources_terminal", "trg_purge_sources"))
    text = f"""-- cybernalar:foreign_keys=off
-- 0007 — Format laporan uji ketahanan (kontrak IPC 1.4, ADR-0026, docs/20).
-- Dibuat oleh scripts/db/gen_0007_resilience_format.py; jangan disunting manual.
--
-- Perubahan: CHECK assessment_sources.detected_format menerima 'resilience-json'
-- (laporan uji ketahanan yang dibuat engine). SQLite tidak dapat mengubah CHECK,
-- jadi tabel dibangun ulang dengan prosedur 12 langkah (seperti 0005).
-- Kolom, indeks, trigger, dan view disalin dari skema 0006 apa adanya; hanya daftar format yang berubah.
-- Data tidak diubah.

DROP VIEW v_finding_provenance;

{table_new};
INSERT INTO assessment_sources_new ({cols})
SELECT {cols}
FROM assessment_sources;
DROP TABLE assessment_sources;
ALTER TABLE assessment_sources_new RENAME TO assessment_sources;
{indexes};
{triggers};
{sql("v_finding_provenance")};
"""
    OUT.write_text(text, encoding="utf-8")
    print(f"wrote {OUT.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
