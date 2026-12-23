"""Membuat db/migrations/0005_import_formats_0_2.sql dari skema 0004 dan registri importer engine.

0005 belum dirilis (hanya di branch feat/importers-0.2), jadi dibuat ulang setiap kali format 0.2.0
bertambah sampai 0.2.0 dirilis. Sesudah rilis, perubahan format memerlukan migrasi baru.
Pemakaian: python3 scripts/db/gen_0005_import_formats.py
"""

from __future__ import annotations

import sqlite3
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "engines" / "security"))
from app.importers.registry import FORMATS  # noqa: E402

OLD = "CHECK (detected_format IN ('sarif-2.1.0','semgrep-json','bandit-json','zap-json','trivy-json','osv-json','unknown'))"
OUT = ROOT / "db" / "migrations" / "0005_import_formats_0_2.sql"


def main() -> None:
    con = sqlite3.connect(":memory:")
    for path in sorted((ROOT / "db" / "migrations").glob("000[1-4]_*.sql")):
        con.execute("PRAGMA foreign_keys=OFF")
        con.executescript("BEGIN;" + path.read_text(encoding="utf-8") + "\nCOMMIT;")

    def sql(name: str) -> str:
        return str(con.execute("SELECT sql FROM sqlite_master WHERE name = ?", (name,)).fetchone()[0])

    table = sql("assessment_sources")
    assert OLD in table, "skema 0004 berubah; periksa CHECK detected_format"
    ids = [f.format_id for f in FORMATS] + ["unknown"]
    new = "CHECK (detected_format IN (" + ",".join(f"'{i}'" for i in ids) + "))"
    table_new = table.replace(OLD, new).replace('CREATE TABLE "assessment_sources"', "CREATE TABLE assessment_sources_new", 1)
    cols = ", ".join(r[1] for r in con.execute("PRAGMA table_info(assessment_sources)"))
    indexes = ";\n".join(sql(n) for n in ("ix_assessment_sources_sha", "ux_sources_active_file", "ix_assessment_sources_assessment"))
    triggers = ";\n".join(sql(n) for n in ("trg_sources_immutable", "trg_sources_terminal", "trg_purge_sources"))
    tools = ", ".join(f.tool for f in FORMATS if f.format_id not in {"sarif-2.1.0", "semgrep-json", "bandit-json", "zap-json", "trivy-json", "osv-json"})
    text = f"""-- cybernalar:foreign_keys=off
-- 0005 — Format impor alat 0.2.0 (kontrak IPC 1.3, docs/18).
-- Dibuat oleh scripts/db/gen_0005_import_formats.py; jangan disunting manual.
--
-- Perubahan: CHECK assessment_sources.detected_format menerima format baru ({tools}).
-- SQLite tidak dapat mengubah CHECK, jadi tabel dibangun ulang dengan prosedur 12 langkah (seperti 0002).
-- Kolom, indeks, trigger, dan view disalin dari skema 0004 apa adanya; hanya daftar format yang berubah.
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
    con.execute("PRAGMA foreign_keys=OFF")
    con.executescript("BEGIN;" + text + "\nCOMMIT;")
    assert con.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    assert not con.execute("PRAGMA foreign_key_check").fetchall()
    assert sql("assessment_sources").replace(new, OLD) == table
    print(f"{OUT.relative_to(ROOT)}: {len(ids) - 1} formats")


if __name__ == "__main__":
    main()
