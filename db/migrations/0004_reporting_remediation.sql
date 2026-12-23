-- cybernalar:foreign_keys=off
-- 0004 — Laporan dan manajemen remediasi (ADR-0023, ADR-0024, 2026-12-23).
--
-- Perubahan:
-- 1. remediation_tasks        : status open, in_progress, pending_verification, resolved, reopened, accepted_risk;
--                               prioritas, penanggung jawab, progres, deskripsi. Status resolved hanya bila ada
--                               verifikasi yang disetujui manusia dan setiap temuan terkait punya bukti verifikasi.
-- 2. remediation_status_history, remediation_notes, remediation_verifications, remediation_verification_evidence:
--                               riwayat status, catatan/progres, dan verifikasi berbukti; semuanya append-only.
-- 3. reports / report_versions / report_version_items / report_exports: laporan sebagai dokumen berversi. Setiap
--                               versi membekukan isi (JSON) dan hash-nya; ekspor dicatat per format.
-- Tabel 0001 reports/report_items tidak pernah ditulis kode aplikasi; barisnya (bila ada) dipindahkan.

-- ------------------------------------------------ 1. remediation_tasks
CREATE TABLE remediation_tasks_new (
  id                        TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id                TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  title                     TEXT NOT NULL CHECK (length(trim(title)) >= 3), -- Judul pekerjaan
  description               TEXT,                          -- Panduan/uraian perbaikan
  assignee                  TEXT,                          -- Penanggung jawab (teks; aplikasi satu pengguna)
  priority                  TEXT NOT NULL DEFAULT 'medium' CHECK (priority IN ('critical','high','medium','low')), -- Prioritas kerja (ditetapkan analis)
  due_date                  TEXT,                          -- Tenggat (YYYY-MM-DD)
  status                    TEXT NOT NULL DEFAULT 'open' CHECK (status IN ('open','in_progress','pending_verification','resolved','reopened','accepted_risk')), -- Status
  progress_percent          INTEGER NOT NULL DEFAULT 0 CHECK (progress_percent BETWEEN 0 AND 100), -- Progres menurut catatan terakhir
  risk_review_due           TEXT,                          -- Wajib untuk accepted_risk
  resolved_verification_id  TEXT REFERENCES remediation_verifications(id), -- Verifikasi yang disetujui (wajib untuk resolved)
  created_by                TEXT NOT NULL REFERENCES users(id), -- Pembuat
  created_at                TEXT NOT NULL,                 -- Waktu dibuat
  updated_at                TEXT NOT NULL,                 -- Waktu diubah
  closed_at                 TEXT,                          -- Waktu resolved/accepted_risk
  CHECK (status <> 'resolved' OR (resolved_verification_id IS NOT NULL AND progress_percent = 100)),
  CHECK (status <> 'accepted_risk' OR risk_review_due IS NOT NULL)
) STRICT;
INSERT INTO remediation_tasks_new (id, project_id, title, description, assignee, priority, due_date, status, progress_percent,
                                   risk_review_due, resolved_verification_id, created_by, created_at, updated_at, closed_at)
SELECT id, project_id, CASE WHEN length(trim(title)) >= 3 THEN title ELSE 'Remediasi ' || title END, guidance, owner_name, 'medium', due_date,
       -- 'verified' lama tidak punya verifikasi bersetuju di skema baru, sehingga dipindahkan ke pending_verification.
       CASE status WHEN 'ready_for_verification' THEN 'pending_verification' WHEN 'verified' THEN 'pending_verification'
                   WHEN 'risk_accepted' THEN 'accepted_risk' ELSE status END,
       0, review_due_at, NULL, created_by, created_at, updated_at, closed_at
FROM remediation_tasks;
DROP TABLE remediation_tasks;
ALTER TABLE remediation_tasks_new RENAME TO remediation_tasks;
CREATE INDEX ix_remediation_project_status ON remediation_tasks(project_id, status);

-- ------------------------------------------------ 2. riwayat, catatan, verifikasi
CREATE TABLE remediation_status_history (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  task_id          TEXT NOT NULL REFERENCES remediation_tasks(id) ON DELETE CASCADE, -- Item remediasi
  from_status      TEXT CHECK (from_status IS NULL OR from_status IN ('open','in_progress','pending_verification','resolved','reopened','accepted_risk')), -- NULL = dibuat
  to_status        TEXT NOT NULL CHECK (to_status IN ('open','in_progress','pending_verification','resolved','reopened','accepted_risk')),
  reason           TEXT NOT NULL CHECK (length(trim(reason)) >= 3), -- Alasan perubahan
  verification_id  TEXT REFERENCES remediation_verifications(id), -- Verifikasi terkait (resolved/ditolak)
  changed_by       TEXT NOT NULL REFERENCES users(id),
  changed_at       TEXT NOT NULL
) STRICT;
CREATE INDEX ix_remediation_history_task ON remediation_status_history(task_id, changed_at);

CREATE TABLE remediation_notes (
  id                TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  task_id           TEXT NOT NULL REFERENCES remediation_tasks(id) ON DELETE CASCADE,
  kind              TEXT NOT NULL CHECK (kind IN ('note','progress')), -- Catatan bebas atau pembaruan progres
  body              TEXT NOT NULL CHECK (length(trim(body)) >= 3),
  progress_percent  INTEGER CHECK (progress_percent IS NULL OR progress_percent BETWEEN 0 AND 100),
  author            TEXT NOT NULL REFERENCES users(id),
  created_at        TEXT NOT NULL,
  CHECK (kind <> 'progress' OR progress_percent IS NOT NULL)
) STRICT;
CREATE INDEX ix_remediation_notes_task ON remediation_notes(task_id, created_at);

CREATE TABLE remediation_verifications (
  id           TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  task_id      TEXT NOT NULL REFERENCES remediation_tasks(id) ON DELETE CASCADE,
  outcome      TEXT NOT NULL CHECK (outcome IN ('approved','rejected')), -- Persetujuan manusia atas bukti verifikasi
  statement    TEXT NOT NULL CHECK (length(trim(statement)) >= 20), -- Pernyataan penyetuju (apa yang diperiksa)
  approved_by  TEXT NOT NULL REFERENCES users(id),
  approved_at  TEXT NOT NULL
) STRICT;
CREATE INDEX ix_remediation_verifications_task ON remediation_verifications(task_id, approved_at);

CREATE TABLE remediation_verification_evidence (
  verification_id  TEXT NOT NULL REFERENCES remediation_verifications(id) ON DELETE CASCADE,
  finding_id       TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan yang diverifikasi
  evidence_id      TEXT NOT NULL REFERENCES finding_evidence(id) ON DELETE CASCADE, -- Bukti setelah perbaikan
  PRIMARY KEY (verification_id, evidence_id)
) STRICT, WITHOUT ROWID;

CREATE TRIGGER trg_remediation_evidence_matches BEFORE INSERT ON remediation_verification_evidence
WHEN NOT EXISTS (SELECT 1 FROM finding_evidence e WHERE e.id = NEW.evidence_id AND e.finding_id = NEW.finding_id)
  OR NOT EXISTS (SELECT 1 FROM remediation_verifications v JOIN remediation_task_findings tf ON tf.task_id = v.task_id
                 WHERE v.id = NEW.verification_id AND tf.finding_id = NEW.finding_id)
BEGIN SELECT RAISE(ABORT, 'bukti verifikasi harus milik temuan yang terkait dengan item remediasi'); END;

-- Resolved hanya dengan verifikasi bersetuju milik item ini, dan setiap temuan terkait punya bukti verifikasi.
CREATE TRIGGER trg_remediation_resolved_needs_approval BEFORE UPDATE OF status ON remediation_tasks
WHEN NEW.status = 'resolved' AND (
  NOT EXISTS (SELECT 1 FROM remediation_verifications v WHERE v.id = NEW.resolved_verification_id AND v.task_id = NEW.id AND v.outcome = 'approved')
  OR NOT EXISTS (SELECT 1 FROM remediation_task_findings tf WHERE tf.task_id = NEW.id)
  OR EXISTS (SELECT 1 FROM remediation_task_findings tf WHERE tf.task_id = NEW.id AND NOT EXISTS (
       SELECT 1 FROM remediation_verification_evidence ve WHERE ve.verification_id = NEW.resolved_verification_id AND ve.finding_id = tf.finding_id)))
BEGIN SELECT RAISE(ABORT, 'resolved memerlukan verifikasi yang disetujui dengan bukti untuk setiap temuan terkait'); END;
CREATE TRIGGER trg_remediation_new_is_open BEFORE INSERT ON remediation_tasks
WHEN NEW.status <> 'open'
BEGIN SELECT RAISE(ABORT, 'item remediasi baru selalu berstatus open'); END;

CREATE TRIGGER trg_remediation_history_no_update BEFORE UPDATE ON remediation_status_history
BEGIN SELECT RAISE(ABORT, 'remediation_status_history bersifat append-only'); END;
CREATE TRIGGER trg_remediation_notes_no_update BEFORE UPDATE ON remediation_notes
BEGIN SELECT RAISE(ABORT, 'remediation_notes bersifat append-only'); END;
CREATE TRIGGER trg_remediation_verifications_no_update BEFORE UPDATE ON remediation_verifications
BEGIN SELECT RAISE(ABORT, 'remediation_verifications bersifat append-only'); END;
CREATE TRIGGER trg_purge_remediation_history BEFORE DELETE ON remediation_status_history WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_remediation_verifications BEFORE DELETE ON remediation_verifications WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;

-- ------------------------------------------------ 3. laporan berversi
CREATE TABLE reports_new (
  id             TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id     TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  assessment_id  TEXT REFERENCES assessments(id) ON DELETE SET NULL, -- Asesmen (opsional; NULL = seluruh proyek)
  template       TEXT NOT NULL CHECK (template IN ('technical','executive','remediation','research_appendix')), -- Templat bawaan
  title          TEXT NOT NULL CHECK (length(trim(title)) >= 3), -- Judul laporan
  created_by     TEXT NOT NULL REFERENCES users(id),
  created_at     TEXT NOT NULL
) STRICT;
INSERT INTO reports_new (id, project_id, assessment_id, template, title, created_by, created_at)
SELECT id, project_id, assessment_id, CASE template WHEN 'developer_remediation' THEN 'remediation' ELSE template END,
       CASE WHEN length(trim(title)) >= 3 THEN title ELSE 'Laporan ' || title END, generated_by, generated_at
FROM reports;

CREATE TABLE report_versions (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  report_id           TEXT NOT NULL REFERENCES reports(id) ON DELETE CASCADE,
  version_no          INTEGER NOT NULL CHECK (version_no >= 1),
  customization_json  TEXT NOT NULL CHECK (json_valid(customization_json)), -- Bagian, teks analis, pilihan redaksi
  content_json        TEXT NOT NULL CHECK (json_valid(content_json)), -- Isi beku (sumber semua format ekspor)
  content_sha256      TEXT NOT NULL CHECK (length(content_sha256) = 64), -- SHA-256 content_json
  finding_count       INTEGER NOT NULL CHECK (finding_count >= 0),
  generated_by        TEXT NOT NULL REFERENCES users(id),
  generated_at        TEXT NOT NULL,                       -- Waktu pembekuan data
  UNIQUE (report_id, version_no)
) STRICT;
-- Baris lama: hanya hash yang pernah disimpan, isinya tidak; ditandai legacy.
INSERT INTO report_versions (id, report_id, version_no, customization_json, content_json, content_sha256, finding_count, generated_by, generated_at)
SELECT id, id, 1, '{}', json_object('legacy', 1, 'metadata', json(metadata_json)), content_sha256,
       (SELECT count(*) FROM report_items i WHERE i.report_id = reports.id), generated_by, generated_at
FROM reports WHERE status = 'generated' AND content_sha256 IS NOT NULL;

CREATE TABLE report_version_items (
  version_id      TEXT NOT NULL REFERENCES report_versions(id) ON DELETE CASCADE,
  finding_id      TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE,
  section         TEXT NOT NULL CHECK (section IN ('validated','rejected','unverified')), -- Kelompok di laporan
  decision_id     TEXT REFERENCES validation_decisions(id), -- Keputusan manusia yang dibekukan
  ai_analysis_id  TEXT REFERENCES ai_analyses(id),         -- Analisis AI yang diungkap (bila ada)
  PRIMARY KEY (version_id, finding_id),
  CHECK (section = 'unverified' OR decision_id IS NOT NULL)
) STRICT, WITHOUT ROWID;
INSERT INTO report_version_items (version_id, finding_id, section, decision_id, ai_analysis_id)
SELECT i.report_id, i.finding_id, CASE i.section WHEN 'verified' THEN 'validated' ELSE 'unverified' END,
       i.decision_id, i.ai_analysis_id
FROM report_items i JOIN report_versions v ON v.id = i.report_id;

CREATE TABLE report_exports (
  id              TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  version_id      TEXT NOT NULL REFERENCES report_versions(id) ON DELETE CASCADE,
  format          TEXT NOT NULL CHECK (format IN ('pdf','docx','json','csv','html','markdown')), -- html/markdown: baris lama saja
  file_path       TEXT,                                    -- Relatif terhadap workspace
  file_sha256     TEXT CHECK (file_sha256 IS NULL OR length(file_sha256) = 64),
  size_bytes      INTEGER CHECK (size_bytes IS NULL OR size_bytes >= 0),
  redaction_json  TEXT NOT NULL CHECK (json_valid(redaction_json)), -- Aturan redaksi yang diterapkan
  exported_by     TEXT NOT NULL REFERENCES users(id),
  exported_at     TEXT NOT NULL
) STRICT;
INSERT INTO report_exports (id, version_id, format, file_path, file_sha256, size_bytes, redaction_json, exported_by, exported_at)
SELECT r.id, v.id, r.format, r.output_path, r.content_sha256, NULL, '{"legacy":true}', r.generated_by, r.generated_at
FROM reports r JOIN report_versions v ON v.id = r.id;

DROP TABLE report_items;
DROP TABLE reports;
ALTER TABLE reports_new RENAME TO reports;
CREATE INDEX ix_reports_project ON reports(project_id, created_at);
CREATE INDEX ix_report_versions_report ON report_versions(report_id, version_no);
CREATE INDEX ix_report_exports_version ON report_exports(version_id, exported_at);

CREATE TRIGGER trg_report_versions_no_update BEFORE UPDATE ON report_versions
BEGIN SELECT RAISE(ABORT, 'report_versions bersifat append-only'); END;
CREATE TRIGGER trg_report_items_no_update BEFORE UPDATE ON report_version_items
BEGIN SELECT RAISE(ABORT, 'report_version_items bersifat append-only'); END;
CREATE TRIGGER trg_report_exports_no_update BEFORE UPDATE ON report_exports
BEGIN SELECT RAISE(ABORT, 'report_exports bersifat append-only'); END;
