"""Hasilkan kamus data (Markdown) dan ERD (Mermaid) dari migrasi SQL.

Sumber deskripsi kolom: komentar "--" di ujung baris kolom pada berkas migrasi.
Jalankan: python tools/db/gen_data_dictionary.py
Keluaran: docs/architecture/data-dictionary.md, docs/architecture/erd.mmd
"""
from __future__ import annotations

import re
import sqlite3
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MIG = sorted((ROOT / "db" / "migrations").glob("*.sql"))
OUT = ROOT / "docs" / "architecture"

TABLE_DOC = {
    "schema_migrations": "Riwayat migrasi yang sudah diterapkan, dengan checksum.",
    "purge_guard": "Sakelar satu baris yang membuka penghapusan permanen hanya di dalam transaksi purge.",
    "users": "Identitas operator lokal untuk atribusi audit. Tidak ada kata sandi.",
    "workspaces": "Satu workspace per berkas basis data; isolasi data antarworkspace.",
    "projects": "Penugasan berizin; induk semua data asesmen.",
    "authorizations": "Catatan izin asesmen: pemberi izin, dokumen, masa berlaku.",
    "authorization_assessment_types": "Jenis asesmen yang diizinkan per otorisasi.",
    "assets": "Target yang diases: repo, aplikasi web, API, manifest, artefak desktop, konfigurasi.",
    "assessment_scopes": "Aturan cakupan (termasuk/pengecualian) yang dipakai untuk menerima atau mengarantina hasil.",
    "assessments": "Satu putaran asesmen di dalam proyek.",
    "assessment_scope_links": "Aturan cakupan yang berlaku untuk tiap asesmen.",
    "assessment_sources": "Berkas hasil alat yang diimpor, disimpan apa adanya dengan hash.",
    "raw_results": "Satu hasil mentah per entri di berkas impor; append-only.",
    "findings": "Temuan ternormalisasi hasil korelasi satu atau lebih hasil mentah.",
    "finding_raw_results": "Korelasi temuan ↔ hasil mentah dengan riwayat penautan dan pemisahan.",
    "finding_evidence": "Bukti pendukung temuan dari impor atau analis.",
    "intel_snapshots": "Versi data eksternal (KEV, EPSS, CWE, OSV) yang dipakai.",
    "cwe_entries": "Katalog CWE luring.",
    "vulnerability_references": "Pengenal kerentanan eksternal (CVE, GHSA, OSV).",
    "vulnerability_intel": "Nilai KEV dan EPSS per referensi per snapshot.",
    "cwe_mappings": "Pemetaan temuan ↔ CWE beserta sumbernya.",
    "cve_mappings": "Pemetaan temuan ↔ CVE/GHSA/OSV.",
    "ai_models": "Model yang terdaftar beserta lokasi eksekusi (lokal/jarak jauh).",
    "cloud_consents": "Persetujuan eksplisit per proyek untuk mengirim data ke penyedia jarak jauh.",
    "ai_analyses": "Hipotesis, narasi, dan baseline AI; append-only.",
    "ai_attributions": "Atribusi SHAP/LIME per hipotesis.",
    "validation_decisions": "Keputusan validasi manusia; append-only, status terkini = keputusan terakhir.",
    "validation_evidence": "Bukti yang dirujuk oleh keputusan validasi.",
    "risk_scores": "Riwayat skor prioritas untuk temuan terkonfirmasi.",
    "remediation_tasks": "Pekerjaan perbaikan dan buktinya.",
    "remediation_task_findings": "Temuan yang dicakup item remediasi.",
    "reports": "Laporan yang diekspor beserta hash isinya.",
    "report_items": "Temuan beku di dalam laporan beserta keputusan dan skor yang dikutip.",
    "engine_jobs": "Job IPC ke engine Python (idempotensi dan pemulihan).",
    "audit_logs": "Log audit berantai hash; tidak dapat diubah.",
    "application_settings": "Pengaturan aplikasi; rahasia hanya sebagai referensi kredensial OS.",
}


def column_docs(sql: str) -> dict[tuple[str, str], str]:
    docs: dict[tuple[str, str], str] = {}
    table = None
    for line in sql.splitlines():
        m = re.match(r"\s*CREATE TABLE (\w+)", line)
        if m:
            table = m.group(1)
            continue
        if table and re.match(r"\s*\)", line):
            table = None
            continue
        if table:
            m = re.match(r"\s*(\w+)\s+(TEXT|INTEGER|REAL)\b.*?--\s*(.+)$", line)
            if m:
                docs[(table, m.group(1))] = m.group(3).strip()
    return docs


def main() -> None:
    sql = "\n".join(p.read_text(encoding="utf-8") for p in MIG)
    con = sqlite3.connect(":memory:")
    con.executescript(sql)
    docs = column_docs(sql)
    tables = [r[0] for r in con.execute(
        "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY rowid")]
    md = ["# Kamus data CyberNalar", "",
          "Dihasilkan dari `db/migrations/*.sql` oleh `tools/db/gen_data_dictionary.py`. Jangan disunting manual.", ""]
    erd = ["erDiagram"]
    for t in tables:
        cols = con.execute(f"PRAGMA table_info({t})").fetchall()
        fks = con.execute(f"PRAGMA foreign_key_list({t})").fetchall()
        fkmap = {f[3]: f"{f[2]}.{f[4]}" for f in fks}
        idx = [r[1] for r in con.execute(f"PRAGMA index_list({t})").fetchall() if not r[1].startswith("sqlite_autoindex")]
        md += [f"## {t}", "", TABLE_DOC.get(t, ""), "",
               "| Kolom | Tipe | Wajib | Kunci | Deskripsi |", "| --- | --- | --- | --- | --- |"]
        for cid, name, ctype, notnull, default, pk in cols:
            key = "PK" if pk else ("FK → " + fkmap[name] if name in fkmap else "")
            if pk and name in fkmap:
                key = "PK, FK → " + fkmap[name]
            md.append(f"| `{name}` | {ctype} | {'ya' if notnull or pk else 'tidak'} | {key} | {docs.get((t, name), '')} |")
        if idx:
            md += ["", "Indeks: " + ", ".join(f"`{i}`" for i in idx)]
        md.append("")
        erd.append(f"    {t} {{")
        for cid, name, ctype, notnull, default, pk in cols:
            tag = " PK" if pk else (" FK" if name in fkmap else "")
            erd.append(f"        {ctype.lower()} {name}{tag}")
        erd.append("    }")
        for f in {(f[2], t) for f in fks}:
            erd.append(f'    {f[0]} ||--o{{ {f[1]} : "has"')
    views = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='view' ORDER BY name")]
    trig = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='trigger' ORDER BY name")]
    md += ["## View", ""] + [f"- `{v}`" for v in views] + ["", "## Pemicu", ""] + [f"- `{t}`" for t in trig] + [""]
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "data-dictionary.md").write_text("\n".join(md), encoding="utf-8")
    (OUT / "erd.mmd").write_text("\n".join(erd) + "\n", encoding="utf-8")
    print(f"{len(tables)} tabel, {len(views)} view, {len(trig)} pemicu → {OUT}")


if __name__ == "__main__":
    main()
