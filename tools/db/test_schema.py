"""Uji skema SQLite CyberNalar: terapkan migrasi ke basis data sementara lalu periksa
aturan provenance, append-only, persetujuan cloud, dan purge.

Jalankan: python tools/db/test_schema.py
"""
from __future__ import annotations

import hashlib
import sqlite3
import sys
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MIGRATIONS = sorted((ROOT / "db" / "migrations").glob("*.sql"))
T = "2026-12-20T02:00:00Z"
H = "a" * 64


def uid() -> str:
    return str(uuid.uuid4())


FK_OFF = "-- cybernalar:foreign_keys=off"


def apply(con: sqlite3.Connection, m: Path) -> None:
    """Meniru MigrationRunner: direktif foreign_keys=off, satu transaksi, foreign_key_check sebelum commit."""
    sql = m.read_text(encoding="utf-8")
    fk_off = sql.startswith(FK_OFF)
    if fk_off:
        con.execute("PRAGMA foreign_keys = OFF")
    con.execute("BEGIN")
    try:
        for statement in split_sql(sql):
            con.execute(statement)
        if fk_off:
            bad = con.execute("PRAGMA foreign_key_check").fetchall()
            assert not bad, f"pelanggaran foreign key setelah {m.name}: {bad[:3]}"
        con.execute(
            "INSERT INTO schema_migrations VALUES (?,?,?,?)",
            (int(m.name[:4]), m.name, hashlib.sha256(m.read_bytes()).hexdigest(), T),
        )
        con.execute("COMMIT")
    except Exception:
        con.execute("ROLLBACK")
        raise
    finally:
        con.execute("PRAGMA foreign_keys = ON")


def split_sql(sql: str) -> list[str]:
    """Memecah skrip menjadi pernyataan lengkap (sqlite3.complete_statement menangani BEGIN...END pemicu)."""
    out, buf = [], ""
    for line in sql.splitlines(keepends=True):
        buf += line
        if sqlite3.complete_statement(buf):
            if buf.strip():
                out.append(buf)
            buf = ""
    assert not buf.strip(), "pernyataan SQL terakhir tidak lengkap"
    return out


def connect(upto: int | None = None) -> sqlite3.Connection:
    con = sqlite3.connect(":memory:", isolation_level=None)
    con.execute("PRAGMA foreign_keys = ON")
    for m in MIGRATIONS:
        if upto is not None and int(m.name[:4]) > upto:
            break
        apply(con, m)
    return con


def expect_fail(con: sqlite3.Connection, sql: str, params: tuple, needle: str, label: str) -> None:
    try:
        con.execute(sql, params)
    except sqlite3.DatabaseError as e:  # IntegrityError dan OperationalError dari RAISE
        assert needle in str(e), f"{label}: pesan tak terduga: {e}"
        print(f"ok  ditolak: {label}")
        return
    raise AssertionError(f"{label}: seharusnya ditolak")



def check_0002(con: sqlite3.Connection, u: str, p: str, a: str, asset: str, f: str, rr: str, src: str) -> None:
    """Aturan migrasi 0002 (ADR-0019)."""
    row = con.execute("SELECT detected_format, support_level, processing_status FROM assessment_sources WHERE id=?", (src,)).fetchone()
    assert row == ("sarif-2.1.0", "L2", "completed"), row
    print("ok  0002: data assessment_sources bertahan setelah pembangunan ulang")
    # Sumber baru: format belum diketahui saat antre, diisi sekali setelah engine selesai.
    s2 = uid()
    con.execute(
        "INSERT INTO assessment_sources (id,assessment_id,asset_id,original_filename,stored_path,sha256,size_bytes,engine_version,imported_by,imported_at) VALUES (?,?,?,?,?,?,?,?,?,?)",
        (s2, a, asset, "bandit.json", f"files/imports/{'b' * 64}", "b" * 64, 9741, "0.2.0", u, T),
    )
    expect_fail(con, "UPDATE assessment_sources SET processing_status='completed' WHERE id=?", (s2,), "CHECK", "selesai tanpa format/level")
    con.execute(
        "UPDATE assessment_sources SET detected_format='bandit-json', support_level='L3', parser_version='bandit-json-1.0.0', processing_status='completed', raw_count=12 WHERE id=?",
        (s2,),
    )
    expect_fail(con, "UPDATE assessment_sources SET detected_format='sarif-2.1.0' WHERE id=?", (s2,), "tidak dapat diubah", "format diubah setelah diisi")
    expect_fail(con, "UPDATE assessment_sources SET processing_status='failed' WHERE id=?", (s2,), "sudah selesai", "status terminal diubah")
    expect_fail(
        con,
        "INSERT INTO assessment_sources (id,assessment_id,original_filename,stored_path,sha256,size_bytes,engine_version,imported_by,imported_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (uid(), a, "lagi.json", "x", "b" * 64, 1, "0.2.0", u, T),
        "UNIQUE", "berkas yang sama diimpor dua kali ke asesmen yang sama",
    )
    s3 = uid()
    con.execute(
        "INSERT INTO assessment_sources (id,assessment_id,original_filename,stored_path,sha256,size_bytes,engine_version,imported_by,imported_at,processing_status,support_level,failure_reason) VALUES (?,?,?,?,?,?,?,?,?,?,?,?)",
        (s3, a, "rusak.json", "y", "c" * 64, 1, "0.2.0", u, T, "failed", "L0", "unsupported_format"),
    )
    con.execute(
        "INSERT INTO assessment_sources (id,assessment_id,original_filename,stored_path,sha256,size_bytes,engine_version,imported_by,imported_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (uid(), a, "rusak.json", "y", "c" * 64, 1, "0.2.0", u, T),
    )
    print("ok  0002: impor yang gagal boleh diulang dengan berkas yang sama")

    rr2 = uid()
    con.execute(
        "INSERT INTO raw_results (id,source_id,json_pointer,rule_id,reported_severity,raw_json,raw_sha256,scope_decision,created_at,tool_name,finding_type,reported_confidence,secret_masked,details_json) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (rr2, s2, "/results/3", "B608", "medium", "{}", H, "in_scope", T, "Bandit", "code", "low", 0, '{"cwe_ids":[89]}'),
    )
    expect_fail(
        con,
        "INSERT INTO raw_results (id,source_id,json_pointer,reported_severity,raw_json,raw_sha256,scope_decision,created_at,reported_confidence) VALUES (?,?,?,?,?,?,?,?,?)",
        (uid(), s2, "/results/4", "low", "{}", H, "in_scope", T, "certain"),
        "CHECK", "keyakinan alat di luar high/medium/low",
    )
    con.execute("INSERT INTO finding_raw_results (finding_id,raw_result_id,correlation_rule,linked_at) VALUES (?,?,?,?)", (f, rr2, "location_cwe", T))
    row = con.execute("SELECT count(*) FROM v_finding_provenance WHERE finding_id=?", (f,)).fetchone()
    assert row == (2,), row
    print("ok  0002: korelasi lintas alat tercatat di provenance")
    con.execute("INSERT INTO cwe_mappings VALUES (?,?,?,?,?)", (f, 78, "tool", 0, T))
    print("ok  0002: CWE dari alat dapat dipetakan sebelum katalog MITRE dimuat")

    f2 = uid()
    con.execute(
        "INSERT INTO findings (id,project_id,first_assessment_id,display_key,fingerprint,finding_type,title,reported_severity,first_seen_at,last_seen_at,asset_id,reported_confidence) VALUES (?,?,?,?,?,?,?,?,?,?,?,?)",
        (f2, p, a, "FND-0143", "d" * 64, "code", "SQLi (alat kedua)", "high", T, T, asset, "medium"),
    )
    expect_fail(
        con,
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at) VALUES (?,?,?,?,?,?)",
        (uid(), f2, "duplicate", "Sama dengan FND-0142", u, T),
        "CHECK", "duplikat tanpa temuan utama",
    )
    expect_fail(
        con,
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at,duplicate_of_finding_id) VALUES (?,?,?,?,?,?,?)",
        (uid(), f2, "duplicate", "Diri sendiri", u, T, f2),
        "CHECK", "duplikat dari dirinya sendiri",
    )
    expect_fail(
        con,
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at,review_due_at) VALUES (?,?,?,?,?,?,?)",
        (uid(), f2, "risk_accepted", "Diterima pemilik", u, T, "2027-06-01"),
        "CHECK", "risiko diterima tanpa pemberi keputusan",
    )
    con.execute(
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at) VALUES (?,?,?,?,?,?)",
        (uid(), f2, "under_review", "Sedang ditinjau", u, T),
    )
    con.execute(
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at,duplicate_of_finding_id) VALUES (?,?,?,?,?,?,?)",
        (uid(), f2, "duplicate", "Lokasi dan CWE sama dengan FND-0142", u, "2026-12-20T02:10:00Z", f),
    )
    row = con.execute("SELECT status, duplicate_of_finding_id FROM v_finding_current_validation WHERE finding_id=?", (f2,)).fetchone()
    assert row == ("duplicate", f), row
    print("ok  0002: status Ditinjau dan Duplikat dengan temuan utama")


def check_0003(con: sqlite3.Connection, u: str, p: str, a: str, f: str, h: str, t: str, m_cloud: str) -> None:
    """Aturan migrasi 0003 (ADR-0020, ADR-0021)."""
    later = "2026-12-21T00:00:00Z"
    m = uid()
    con.execute(
        "INSERT INTO ai_models (id,name,version,kind,provider,locality,endpoint_host,enabled,registered_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (m, "qwen3:4b", "sha256:abc", "llm_analyst", "ollama", "local", "127.0.0.1:11434", 1, t),
    )
    cols = "id,finding_id,model_id,analysis_kind,status,label,explanation_method,output_json,input_fingerprint,engine_version,created_at"
    expect_fail(
        con, f"INSERT INTO ai_analyses ({cols}) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m, "finding_analysis", "completed", "likely_false_positive", "none", "{}", h, "0.3.0", later),
        "CHECK", "label AI tanpa kutipan bukti",
    )
    fa = uid()
    con.execute(
        f"INSERT INTO ai_analyses ({cols},prompt_version,kb_snapshot_id,version_no) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (fa, f, m, "finding_analysis", "completed", "likely_false_positive", "evidence_citation", '{"summary":"x"}', h, "0.3.0", later,
         "cn-ai-2026.12.1", "da99ca32749a9709", 1),
    )
    label = con.execute("SELECT label FROM v_finding_latest_hypothesis WHERE finding_id=?", (f,)).fetchone()[0]
    assert label == "likely_false_positive", label
    print("ok  0003: analisis temuan berbasis bukti menjadi hipotesis terbaru")
    con.execute(
        "INSERT INTO ai_analysis_references VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (fa, "R1", "mitre-cwe@4.17#ab", "mitre-cwe", "4.17", "CWE-89", "", "https://cwe.mitre.org/data/definitions/89.html",
         "CWE Terms of Use", 0.7, 1),
    )
    expect_fail(con, "UPDATE ai_analysis_references SET cited=0 WHERE analysis_id=?", (fa,), "append-only", "ubah rujukan")
    expect_fail(
        con, f"INSERT INTO ai_analyses ({cols}) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), None, m, "assessment_summary", "completed", None, "none", "{}", h, "0.3.0", later),
        "CHECK", "ringkasan tanpa asesmen",
    )
    con.execute(
        "INSERT INTO ai_analyses (id,assessment_id,model_id,analysis_kind,status,output_json,input_fingerprint,engine_version,created_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (uid(), a, m, "assessment_summary", "completed", "{}", h, "0.3.0", later),
    )
    expect_fail(
        con, f"INSERT INTO ai_analyses ({cols}) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m, "correlation_review", "completed", None, "none", "{}", h, "0.3.0", later),
        "CHECK", "korelasi tanpa temuan kedua",
    )
    expect_fail(
        con, f"INSERT INTO ai_analyses ({cols}) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m, "narration", "completed", "likely_true_positive", "evidence_citation", "{}", h, "0.3.0", later),
        "CHECK", "label pada narasi",
    )
    consent = uid()
    con.execute(
        "INSERT INTO cloud_consents VALUES (?,?,?,?,?,?,?,?,?,?)",
        (consent, p, m_cloud, "analysis", '["finding_metadata"]', "standard", u, t, "2027-06-01T00:00:00Z", None),
    )
    con.execute(
        "INSERT INTO ai_analyses (id,assessment_id,model_id,analysis_kind,status,output_json,input_fingerprint,engine_version,data_left_device,consent_id,created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), a, m_cloud, "assessment_summary", "completed", "{}", h, "0.3.0", 1, consent, later),
    )
    print("ok  0003: persetujuan analysis berlaku untuk ringkasan asesmen di proyek yang sama")
    expect_fail(
        con, "INSERT INTO ai_analysis_reviews VALUES (?,?,?,?,?,?)", (uid(), fa, "rejected", "salah", u, later),
        "CHECK", "penolakan analisis AI tanpa catatan memadai",
    )
    rv = uid()
    con.execute("INSERT INTO ai_analysis_reviews VALUES (?,?,?,?,?,?)", (rv, fa, "rejected", "Sanitizer tidak dikenali model.", u, later))
    con.execute("INSERT INTO ai_review_items VALUES (?,?,?,?)", (rv, "observed_evidence[0]", "agree", None))
    con.execute("INSERT INTO ai_review_items VALUES (?,?,?,?)", (rv, "assessment", "disagree", "Input disanitasi di baris 41."))
    expect_fail(con, "UPDATE ai_analysis_reviews SET verdict='accepted' WHERE id=?", (rv,), "append-only", "ubah tinjauan AI")
    status = con.execute("SELECT status FROM v_finding_current_validation WHERE finding_id=?", (f,)).fetchone()[0]
    assert status == "not_validated", status
    print("ok  0003: tinjauan AI tidak mengubah status validasi temuan")
    rk = uid()
    con.execute(
        "INSERT INTO priority_rankings VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (rk, p, None, "topsis", "topsis-v1", "equal", '{"technical_severity":0.5}', "{}", "mean", 1, None, "[]", 1, "0.3.0", u, later),
    )
    con.execute("INSERT INTO priority_ranking_items VALUES (?,?,?,?,?,?,?)", (rk, f, 1, 0.71, 7.95, "[]", "{}"))
    expect_fail(con, "UPDATE priority_ranking_items SET rank=2", (), "append-only", "ubah peringkat")
    expect_fail(
        con, "INSERT INTO priority_rankings VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), p, None, "magic", "x", "equal", "{}", "{}", "mean", 1, None, "[]", 0, "0.3.0", u, later),
        "CHECK", "metode prioritas tidak dikenal",
    )
    print("ok  0003: peringkat prioritas dibekukan append-only")
    expect_fail(con, "UPDATE assets SET criticality=6", (), "CHECK", "kekritisan aset di luar 1-5")
    con.execute("UPDATE assets SET criticality=4")


def check_0004(con: sqlite3.Connection, u: str, p: str, f: str, t: str) -> None:
    """Aturan migrasi 0004 (ADR-0023, ADR-0024)."""
    ins = "INSERT INTO remediation_tasks (id,project_id,title,status,priority,created_by,created_at,updated_at) VALUES (?,?,?,?,?,?,?,?)"
    expect_fail(con, ins, (uid(), p, "Prepared statement", "resolved", "high", u, t, t), "baru selalu berstatus open", "item baru langsung resolved")
    task = uid()
    con.execute(ins, (task, p, "Ganti query dengan prepared statement", "open", "high", u, t, t))
    con.execute("INSERT INTO remediation_task_findings VALUES (?,?)", (task, f))
    expect_fail(con, "UPDATE remediation_tasks SET status='resolved', progress_percent=100 WHERE id=?", (task,), "memerlukan verifikasi", "resolved tanpa verifikasi")
    ev, other_f, other_ev = uid(), uid(), uid()
    con.execute(
        "INSERT INTO finding_evidence (id,finding_id,evidence_type,origin,summary,created_by,created_at) VALUES (?,?,?,?,?,?,?)",
        (ev, f, "note", "analyst", "Uji ulang setelah perbaikan", u, t),
    )
    con.execute(
        "INSERT INTO findings (id,project_id,first_assessment_id,display_key,fingerprint,finding_type,title,reported_severity,first_seen_at,last_seen_at) "
        "SELECT ?,?,first_assessment_id,?,?,?,?,?,?,? FROM findings WHERE id=?",
        (other_f, p, "FND-0900", "b" * 64, "code", "Temuan lain", "low", t, t, f),
    )
    con.execute(
        "INSERT INTO finding_evidence (id,finding_id,evidence_type,origin,summary,created_by,created_at) VALUES (?,?,?,?,?,?,?)",
        (other_ev, other_f, "note", "analyst", "Bukti temuan lain", u, t),
    )
    ver = uid()
    expect_fail(
        con, "INSERT INTO remediation_verifications VALUES (?,?,?,?,?,?)", (ver, task, "approved", "terlalu pendek", u, t),
        "CHECK", "pernyataan persetujuan terlalu pendek",
    )
    con.execute(
        "INSERT INTO remediation_verifications VALUES (?,?,?,?,?,?)",
        (ver, task, "approved", "Query diuji ulang dengan sqlmap; tidak lagi rentan.", u, t),
    )
    expect_fail(
        con, "INSERT INTO remediation_verification_evidence VALUES (?,?,?)", (ver, other_f, other_ev),
        "harus milik temuan", "bukti temuan yang tidak terkait",
    )
    expect_fail(
        con, "INSERT INTO remediation_verification_evidence VALUES (?,?,?)", (ver, f, other_ev),
        "harus milik temuan", "bukti milik temuan lain",
    )
    expect_fail(
        con, "UPDATE remediation_tasks SET status='resolved', progress_percent=100, resolved_verification_id=? WHERE id=?", (ver, task),
        "memerlukan verifikasi", "resolved tanpa bukti per temuan",
    )
    con.execute("INSERT INTO remediation_verification_evidence VALUES (?,?,?)", (ver, f, ev))
    expect_fail(
        con, "UPDATE remediation_tasks SET status='resolved', progress_percent=90, resolved_verification_id=? WHERE id=?", (ver, task),
        "CHECK", "resolved dengan progres di bawah 100",
    )
    con.execute("UPDATE remediation_tasks SET status='resolved', progress_percent=100, resolved_verification_id=? WHERE id=?", (ver, task))
    rejected = uid()
    con.execute(
        "INSERT INTO remediation_verifications VALUES (?,?,?,?,?,?)",
        (rejected, task, "rejected", "Bukti belum menunjukkan perbaikan di produksi.", u, t),
    )
    expect_fail(
        con, "UPDATE remediation_tasks SET resolved_verification_id=?, status='resolved' WHERE id=?", (rejected, task),
        "memerlukan verifikasi", "resolved dengan verifikasi yang ditolak",
    )
    print("ok  0004: resolved hanya dengan verifikasi bersetuju dan bukti per temuan")
    expect_fail(con, "UPDATE remediation_tasks SET status='accepted_risk' WHERE id=?", (task,), "CHECK", "risiko diterima tanpa tanggal tinjau")
    h = uid()
    con.execute("INSERT INTO remediation_status_history VALUES (?,?,?,?,?,?,?,?)", (h, task, None, "open", "Dibuat", None, u, t))
    expect_fail(con, "UPDATE remediation_status_history SET reason='x' WHERE id=?", (h,), "append-only", "ubah riwayat status")
    expect_fail(con, "DELETE FROM remediation_status_history WHERE id=?", (h,), "purge", "hapus riwayat status")
    expect_fail(
        con, "INSERT INTO remediation_notes VALUES (?,?,?,?,?,?,?)", (uid(), task, "progress", "Setengah jalan", None, u, t),
        "CHECK", "catatan progres tanpa persen",
    )

    rep, v1 = uid(), uid()
    con.execute("INSERT INTO reports VALUES (?,?,?,?,?,?,?)", (rep, p, None, "technical", "Asesmen Portal", u, t))
    con.execute(
        "INSERT INTO report_versions VALUES (?,?,?,?,?,?,?,?,?)", (v1, rep, 1, "{}", '{"sections":[]}', H, 1, u, t),
    )
    expect_fail(
        con, "INSERT INTO report_version_items VALUES (?,?,?,?,?)", (v1, f, "validated", None, None),
        "CHECK", "temuan tervalidasi tanpa keputusan",
    )
    con.execute("INSERT INTO report_version_items VALUES (?,?,?,?,?)", (v1, f, "unverified", None, None))
    expect_fail(
        con, "INSERT INTO report_versions VALUES (?,?,?,?,?,?,?,?,?)", (uid(), rep, 1, "{}", "{}", H, 0, u, t),
        "UNIQUE", "nomor versi ganda",
    )
    expect_fail(con, "UPDATE report_versions SET content_json='{}' WHERE id=?", (v1,), "append-only", "ubah isi versi laporan")
    con.execute(
        "INSERT INTO report_exports VALUES (?,?,?,?,?,?,?,?,?)", (uid(), v1, "pdf", "exports/a.pdf", H, 10, "{}", u, t),
    )
    expect_fail(
        con, "INSERT INTO report_exports VALUES (?,?,?,?,?,?,?,?,?)", (uid(), v1, "exe", None, None, None, "{}", u, t),
        "CHECK", "format ekspor tak dikenal",
    )
    print("ok  0004: versi laporan dan riwayat ekspor append-only")


def main() -> int:
    # Data dibuat pada skema 0001, lalu migrasi berikutnya diterapkan di atasnya (uji jalur peningkatan).
    con = connect(upto=1)
    u, w, p, a, auth, asset, scope = (uid() for _ in range(7))
    con.execute("INSERT INTO users VALUES (?,?,?,?,?,?)", (u, "Analis", H, "analyst", 1, T))
    con.execute("INSERT INTO workspaces VALUES (?,?,?,?,?,?,?,?)", (w, 1, "WS", "/ws", 1, None, u, T))
    con.execute(
        "INSERT INTO projects (id,workspace_id,name,asset_owner,status,created_by,created_at,updated_at) VALUES (?,?,?,?,?,?,?,?)",
        (p, w, "Portal Akademik (demo)", "Biro TI", "active", u, T, T),
    )
    con.execute(
        "INSERT INTO authorizations VALUES (?,?,?,?,?,?,?,?,?,?)",
        (auth, p, "Kepala Biro TI", "auth/izin.pdf", H, "2026-12-01", "2026-12-24", u, T, None),
    )
    con.execute("INSERT INTO authorization_assessment_types VALUES (?,?)", (auth, "sast"))
    con.execute(
        "INSERT INTO assets VALUES (?,?,?,?,?,?,?,?)",
        (asset, p, "source_repository", "portal", "github.com/org/portal", None, None, T),
    )
    con.execute(
        "INSERT INTO assessment_scopes VALUES (?,?,?,?,?,?,?,?,?)",
        (scope, p, auth, asset, "include", "path_glob", "src/**", None, T),
    )
    con.execute(
        "INSERT INTO assessments (id,project_id,name,domain,created_by,created_at) VALUES (?,?,?,?,?,?)",
        (a, p, "SAST rilis 2.4", "sast", u, T),
    )
    con.execute("INSERT INTO assessment_scope_links VALUES (?,?)", (a, scope))
    src = uid()
    con.execute(
        "INSERT INTO assessment_sources (id,assessment_id,original_filename,stored_path,sha256,size_bytes,detected_format,support_level,tool_name,tool_version,parser_version,engine_version,processing_status,imported_by,imported_at) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (src, a, "semgrep.sarif", f"imports/aa/{H}", H, 2100000, "sarif-2.1.0", "L2", "Semgrep", "1.x", "sarif-0.1", "0.1.0", "completed", u, T),
    )
    rr = uid()
    con.execute(
        "INSERT INTO raw_results VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (rr, src, "/runs/0/results/17", "python.sqli", "error", "high", "SQLi", "src/api/user.py", 42, 5, 42, 58, '{"ruleId":"python.sqli"}', H, "in_scope", T),
    )
    f = uid()
    con.execute(
        "INSERT INTO findings VALUES (?,?,?,?,?,?,?,?,?,?,?,?)",
        (f, p, a, "FND-0142", H, "code", "SQL injection pada parameter id", None, "src/api/user.py:42", "high", T, T),
    )
    con.execute("INSERT INTO finding_raw_results VALUES (?,?,?,?,?,?,?)", (f, rr, "primary", T, None, None, None))
    snap = uid()
    con.execute("INSERT INTO intel_snapshots VALUES (?,?,?,?,?,?,?)", (snap, "mitre_cwe", "4.17", T, H, "MITRE CWE Terms of Use", 1))
    con.execute("INSERT INTO cwe_entries VALUES (?,?,?,?)", (89, "SQL Injection", "Base", snap))
    con.execute("INSERT INTO cwe_mappings VALUES (?,?,?,?,?)", (f, 89, "tool", 1, T))
    m_old, an_old = uid(), uid()
    con.execute(
        "INSERT INTO ai_models (id,name,version,kind,provider,locality,artifact_sha256,enabled,registered_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (m_old, "xai-vd", "0.2", "xai_vd_classifier", "local_engine", "local", H, 1, T),
    )
    con.execute(
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,label,score,calibrated,explanation_method,input_fingerprint,seed,engine_version,created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (an_old, f, m_old, "hypothesis", "completed", "likely_true_positive", 0.7, 1, "shap", H, 1, "0.1.0", T),
    )
    con.execute("INSERT INTO ai_attributions VALUES (?,?,?,?,?,?)", (an_old, "shap", 1, "taint", 0.3, None))
    # Baris skema lama untuk remediasi dan laporan (0001 tidak pernah ditulis aplikasi, tetapi migrasi harus aman).
    t_old, r_old = uid(), uid()
    con.execute(
        "INSERT INTO remediation_tasks (id,project_id,title,owner_name,status,review_due_at,created_by,created_at,updated_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (t_old, p, "Rotasi kunci", "Tim Infra", "ready_for_verification", None, u, T, T),
    )
    con.execute("INSERT INTO remediation_task_findings VALUES (?,?)", (t_old, f))
    con.execute(
        "INSERT INTO reports (id,project_id,template,format,title,content_sha256,metadata_json,status,generated_by,generated_at) VALUES (?,?,?,?,?,?,?,?,?,?)",
        (r_old, p, "developer_remediation", "html", "Laporan lama", H, '{"tools":1}', "generated", u, T),
    )
    con.execute("INSERT INTO report_items (report_id,finding_id,section) VALUES (?,?,?)", (r_old, f, "status"))
    for m in MIGRATIONS[1:]:
        apply(con, m)
    row = con.execute("SELECT status, assignee, priority FROM remediation_tasks WHERE id=?", (t_old,)).fetchone()
    assert row == ("pending_verification", "Tim Infra", "medium"), row
    row = con.execute(
        "SELECT r.template, v.version_no, v.content_sha256, (SELECT count(*) FROM report_version_items WHERE version_id=v.id), "
        "(SELECT format FROM report_exports WHERE version_id=v.id) FROM reports r JOIN report_versions v ON v.report_id=r.id WHERE r.id=?",
        (r_old,),
    ).fetchone()
    assert row == ("remediation", 1, H, 1, "html"), row
    print("ok  0004: item remediasi dan laporan skema lama dipindahkan")
    row = con.execute("SELECT analysis_kind, label, version_no FROM ai_analyses WHERE id=?", (an_old,)).fetchone()
    assert row == ("hypothesis", "likely_true_positive", 1), row
    assert con.execute("SELECT count(*) FROM ai_attributions WHERE analysis_id=?", (an_old,)).fetchone()[0] == 1
    print("ok  0003: analisis AI dan atribusi dari skema lama bertahan")
    print(f"ok  migrasi {', '.join(m.name[:4] for m in MIGRATIONS[1:])} diterapkan di atas data 0001")
    check_0002(con, u, p, a, asset, f, rr, src)

    # provenance tersambung
    # Temuan punya lebih dari satu hasil mentah setelah check_0002 (korelasi lintas alat), jadi pilih yang asli.
    row = con.execute(
        "SELECT json_pointer, source_sha256 FROM v_finding_provenance WHERE finding_id=? AND raw_result_id=?", (f, rr)
    ).fetchone()
    assert row == ("/runs/0/results/17", H), row
    print("ok  provenance temuan → hasil mentah → berkas impor")

    expect_fail(con, "UPDATE raw_results SET message='x' WHERE id=?", (rr,), "append-only", "ubah hasil mentah")
    expect_fail(con, "UPDATE assessment_sources SET sha256=? WHERE id=?", ("b" * 64, src), "tidak dapat diubah", "ubah hash berkas impor")
    con.execute("UPDATE assessment_sources SET withdrawn_at=? WHERE id=?", (T, src))
    print("ok  berkas impor dapat ditarik (withdrawn_at)")
    expect_fail(con, "DELETE FROM raw_results WHERE id=?", (rr,), "purge", "hapus hasil mentah tanpa purge")

    # AI: hipotesis tegas tanpa atribusi ditolak; model cloud tanpa persetujuan ditolak
    m_local, m_cloud = uid(), uid()
    con.execute(
        "INSERT INTO ai_models (id,name,version,kind,provider,locality,artifact_sha256,enabled,registered_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (m_local, "xai-vd", "0.3", "xai_vd_classifier", "local_engine", "local", H, 1, T),
    )
    expect_fail(
        con,
        "INSERT INTO ai_models (id,name,version,kind,provider,locality,enabled,registered_at) VALUES (?,?,?,?,?,?,?,?)",
        (uid(), "gpt-oss:120b-cloud", "1", "llm_narrator", "ollama", "local", 1, T),
        "CHECK", "model Ollama -cloud dicatat sebagai lokal",
    )
    con.execute(
        "INSERT INTO ai_models (id,name,version,kind,provider,locality,endpoint_host,credential_ref,enabled,registered_at) VALUES (?,?,?,?,?,?,?,?,?,?)",
        (m_cloud, "router-default", "1", "llm_narrator", "9router", "remote", "vm.internal:20128", "cybernalar/9router", 1, T),
    )
    expect_fail(
        con,
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,label,score,explanation_method,input_fingerprint,engine_version,created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m_local, "hypothesis", "completed", "likely_true_positive", 0.81, "none", H, "0.1.0", T),
        "CHECK", "hipotesis tegas tanpa atribusi",
    )
    an = uid()
    con.execute(
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,label,score,calibrated,explanation_method,input_fingerprint,seed,engine_version,created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)",
        (an, f, m_local, "hypothesis", "completed", "likely_true_positive", 0.81, 1, "shap", H, 42, "0.1.0", T),
    )
    con.execute("INSERT INTO ai_attributions VALUES (?,?,?,?,?,?)", (an, "shap", 1, "taint_to_sink", 0.42, None))
    expect_fail(
        con,
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,narration_text,input_fingerprint,engine_version,created_at) VALUES (?,?,?,?,?,?,?,?,?)",
        (uid(), f, m_cloud, "narration", "completed", "teks", H, "0.1.0", T),
        "data_left_device", "model jarak jauh tanpa penanda data keluar",
    )
    expect_fail(
        con,
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,narration_text,input_fingerprint,engine_version,data_left_device,created_at) VALUES (?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m_cloud, "narration", "completed", "teks", H, "0.1.0", 1, T),
        "CHECK", "data keluar tanpa persetujuan",
    )
    consent = uid()
    con.execute(
        "INSERT INTO cloud_consents VALUES (?,?,?,?,?,?,?,?,?,?)",
        (consent, p, m_cloud, "narration", '["finding_title","cwe"]', "strict", u, T, "2027-01-20T00:00:00Z", None),
    )
    con.execute(
        "INSERT INTO ai_analyses (id,finding_id,model_id,analysis_kind,status,narration_text,input_fingerprint,engine_version,data_left_device,consent_id,created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?)",
        (uid(), f, m_cloud, "narration", "completed", "teks", H, "0.1.0", 1, consent, T),
    )
    print("ok  narasi cloud tersimpan hanya dengan persetujuan yang berlaku")
    check_0003(con, u, p, a, f, H, T, m_cloud)
    expect_fail(con, "UPDATE ai_analyses SET score=0.1 WHERE id=?", (an,), "append-only", "ubah hipotesis")

    # validasi manusia dan prioritas
    d1 = uid()
    expect_fail(
        con,
        "INSERT INTO risk_scores VALUES (?,?,?,?,?,?,?,?)",
        (uid(), f, d1, "prio-v1", 92, "{}", None, T),
        "terkonfirmasi", "skor untuk keputusan yang tidak ada",
    )
    con.execute(
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at,ai_analysis_seen_id) VALUES (?,?,?,?,?,?,?)",
        (d1, f, "needs_more_evidence", "Perlu bukti reproduksi", u, T, an),
    )
    expect_fail(
        con, "INSERT INTO risk_scores VALUES (?,?,?,?,?,?,?,?)", (uid(), f, d1, "prio-v1", 92, "{}", None, T),
        "terkonfirmasi", "skor untuk temuan belum terkonfirmasi",
    )
    d2 = uid()
    con.execute(
        "INSERT INTO validation_decisions (id,finding_id,status,reason,decided_by,decided_at,supersedes_id) VALUES (?,?,?,?,?,?,?)",
        (d2, f, "confirmed", "Input tidak diparameterisasi; direproduksi", u, "2026-12-20T02:05:00Z", d1),
    )
    status = con.execute("SELECT status FROM v_finding_current_validation WHERE finding_id=?", (f,)).fetchone()[0]
    assert status == "confirmed", status
    print("ok  status terkini = keputusan terakhir (riwayat tetap)")
    rs = uid()
    con.execute("INSERT INTO risk_scores VALUES (?,?,?,?,?,?,?,?)", (rs, f, d2, "prio-v1", 92, '{"severity":0.9}', None, T))
    check_0004(con, u, p, f, T)
    expect_fail(con, "UPDATE validation_decisions SET status='false_positive' WHERE id=?", (d2,), "append-only", "ubah keputusan")
    expect_fail(
        con,
        "INSERT INTO application_settings VALUES (?,?,?,?,?,?)",
        ("ai.openai_api_key", '"sk-123"', "string", 0, u, T),
        "CHECK", "kunci API disimpan sebagai pengaturan biasa",
    )

    # audit append-only
    con.execute(
        "INSERT INTO audit_logs (id,occurred_at,actor_user_id,action,object_type,object_id,project_id,details_json,prev_hash,entry_hash) VALUES (?,?,?,?,?,?,?,?,?,?)",
        (uid(), T, u, "validation.decided", "finding", f, p, "{}", "0" * 64, H),
    )
    expect_fail(con, "UPDATE audit_logs SET action='x'", (), "tidak dapat diubah", "ubah audit")
    expect_fail(con, "DELETE FROM audit_logs", (), "retensi", "hapus audit")

    # purge proyek: ditolak tanpa guard, berhasil dengan guard, audit tetap ada
    expect_fail(con, "DELETE FROM projects WHERE id=?", (p,), "purge", "hapus proyek tanpa konfirmasi")
    con.execute("BEGIN")
    con.execute("UPDATE purge_guard SET allow_purge=1")
    con.execute("DELETE FROM projects WHERE id=?", (p,))
    con.execute("UPDATE purge_guard SET allow_purge=0")
    con.execute("COMMIT")
    left = con.execute("SELECT (SELECT count(*) FROM findings),(SELECT count(*) FROM raw_results),(SELECT count(*) FROM audit_logs)").fetchone()
    assert left == (0, 0, 1), left
    print("ok  purge proyek menghapus data turunan; log audit bertahan")

    fk = con.execute("PRAGMA foreign_key_check").fetchall()
    assert not fk, fk
    assert con.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    tables = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name")]
    print(f"ok  {len(tables)} tabel, integrity_check ok, foreign_key_check bersih")
    return 0


if __name__ == "__main__":
    sys.exit(main())

