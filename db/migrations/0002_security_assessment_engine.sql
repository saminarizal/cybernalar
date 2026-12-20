-- cybernalar:foreign_keys=off
-- 0002 — Mesin asesmen keamanan (ADR-0019, 2026-12-20).
--
-- Baris pertama adalah direktif untuk MigrationRunner: foreign key dimatikan SEBELUM transaksi
-- dibuka (PRAGMA foreign_keys tidak berlaku di dalam transaksi), `PRAGMA foreign_key_check` harus
-- kosong sebelum COMMIT, lalu foreign key dinyalakan kembali. Tabel yang CHECK-nya berubah dibangun
-- ulang dengan prosedur 12 langkah SQLite (https://www.sqlite.org/lang_altertable.html#otheralter).
--
-- Perubahan:
-- 1. assessment_sources : format semgrep-json/bandit-json; aset terdampak; ringkasan impor; metadata
--                         format boleh kosong selama berkas belum diproses (diisi sekali oleh hasil engine).
-- 2. raw_results        : kolom normalisasi (alat, jenis, keyakinan alat, status alat, rahasia disamarkan, detail).
-- 3. findings           : aset terdampak dan keyakinan menurut alat.
-- 4. finding_raw_results: aturan korelasi package_vuln dan alert_instance.
-- 5. cwe_mappings       : CWE dari alat dapat dipetakan sebelum katalog MITRE luring dimuat (tanpa FK ke cwe_entries).
-- 6. validation_decisions: status under_review dan duplicate (+ target duplikat) serta pemberi keputusan risiko.

-- ------------------------------------------------ objek yang merujuk tabel yang dibangun ulang
DROP VIEW v_finding_current_validation;
DROP VIEW v_finding_provenance;
DROP TRIGGER trg_risk_requires_confirmed;

-- ------------------------------------------------ 1. assessment_sources
CREATE TABLE assessment_sources_new (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  assessment_id      TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen tujuan impor
  asset_id           TEXT REFERENCES assets(id) ON DELETE SET NULL, -- Aset yang dinilai oleh laporan ini
  original_filename  TEXT NOT NULL,                        -- Nama berkas asli (hanya tampilan; tidak dipakai sebagai path)
  stored_path        TEXT NOT NULL,                        -- Path relatif berbasis isi di workspace
  sha256             TEXT NOT NULL CHECK (length(sha256) = 64), -- Hash berkas asli
  size_bytes         INTEGER NOT NULL CHECK (size_bytes > 0), -- Ukuran berkas
  detected_format    TEXT NOT NULL DEFAULT 'unknown' CHECK (detected_format IN ('sarif-2.1.0','semgrep-json','bandit-json','zap-json','trivy-json','osv-json','unknown')), -- Format terdeteksi engine
  support_level      TEXT CHECK (support_level IS NULL OR support_level IN ('L0','L1','L2','L3')), -- Level dukungan importer (ADR-0019 §3)
  tool_name          TEXT,                                 -- Nama alat dari laporan
  tool_version       TEXT,                                 -- Versi alat dari laporan
  parser_version     TEXT,                                 -- Versi importer di engine
  engine_version     TEXT NOT NULL,                        -- Versi engine Python
  engine_job_id      TEXT REFERENCES engine_jobs(id),      -- Job import.parse
  processing_status  TEXT NOT NULL DEFAULT 'queued' CHECK (processing_status IN ('queued','reading','validating','normalizing','correlating','completed','failed','cancelled')), -- Tahap pemrosesan
  failure_reason     TEXT,                                 -- Sebab gagal (kode problem + penjelasan aman)
  raw_count          INTEGER CHECK (raw_count IS NULL OR raw_count >= 0), -- Jumlah hasil mentah
  in_scope_count     INTEGER CHECK (in_scope_count IS NULL OR in_scope_count >= 0), -- Hasil dalam cakupan
  quarantined_count  INTEGER CHECK (quarantined_count IS NULL OR quarantined_count >= 0), -- Hasil di luar cakupan (dikarantina/dikecualikan)
  new_finding_count  INTEGER CHECK (new_finding_count IS NULL OR new_finding_count >= 0), -- Temuan baru
  merged_finding_count INTEGER CHECK (merged_finding_count IS NULL OR merged_finding_count >= 0), -- Digabung ke temuan yang sudah ada
  warnings_json      TEXT CHECK (warnings_json IS NULL OR json_valid(warnings_json)), -- Peringatan importer
  imported_by        TEXT NOT NULL REFERENCES users(id),   -- Pengimpor
  imported_at        TEXT NOT NULL,                        -- Waktu impor dimulai
  finished_at        TEXT,                                 -- Waktu selesai/gagal/batal
  withdrawn_at       TEXT,                                 -- Ditarik (tetap tercatat); bukan penghapusan
  CHECK (processing_status <> 'completed' OR (support_level IN ('L1','L2','L3') AND detected_format <> 'unknown' AND parser_version IS NOT NULL)),
  CHECK (support_level IS NOT 'L0' OR processing_status IN ('failed','cancelled'))
) STRICT;
INSERT INTO assessment_sources_new (id, assessment_id, original_filename, stored_path, sha256, size_bytes, detected_format,
  support_level, tool_name, tool_version, parser_version, engine_version, processing_status, failure_reason, imported_by,
  imported_at, withdrawn_at)
SELECT id, assessment_id, original_filename, stored_path, sha256, size_bytes, detected_format, support_level, tool_name,
  tool_version, parser_version, engine_version, processing_status, failure_reason, imported_by, imported_at, withdrawn_at
FROM assessment_sources;
DROP TABLE assessment_sources;
ALTER TABLE assessment_sources_new RENAME TO assessment_sources;
CREATE INDEX ix_assessment_sources_sha ON assessment_sources(sha256);
-- Berkas yang sama hanya sekali per asesmen; impor yang gagal/dibatalkan atau ditarik boleh diulang.
CREATE UNIQUE INDEX ux_sources_active_file ON assessment_sources(assessment_id, sha256)
  WHERE processing_status NOT IN ('failed','cancelled') AND withdrawn_at IS NULL;
CREATE INDEX ix_assessment_sources_assessment ON assessment_sources(assessment_id, imported_at);

-- Identitas berkas tidak berubah; format hanya dapat diisi sekali dari 'unknown'.
CREATE TRIGGER trg_sources_immutable BEFORE UPDATE ON assessment_sources
WHEN NEW.original_filename IS NOT OLD.original_filename OR NEW.stored_path IS NOT OLD.stored_path
  OR NEW.sha256 IS NOT OLD.sha256 OR NEW.size_bytes IS NOT OLD.size_bytes OR NEW.assessment_id IS NOT OLD.assessment_id
  OR NEW.asset_id IS NOT OLD.asset_id OR NEW.imported_by IS NOT OLD.imported_by OR NEW.imported_at IS NOT OLD.imported_at
  OR (OLD.detected_format <> 'unknown' AND NEW.detected_format IS NOT OLD.detected_format)
BEGIN SELECT RAISE(ABORT, 'identitas berkas impor tidak dapat diubah'); END;
CREATE TRIGGER trg_sources_terminal BEFORE UPDATE OF processing_status ON assessment_sources
WHEN OLD.processing_status IN ('completed','failed','cancelled') AND NEW.processing_status IS NOT OLD.processing_status
BEGIN SELECT RAISE(ABORT, 'status impor yang sudah selesai tidak dapat diubah'); END;
CREATE TRIGGER trg_purge_sources BEFORE DELETE ON assessment_sources WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'berkas impor ditarik, bukan dihapus; penghapusan hanya lewat purge'); END;

-- ------------------------------------------------ 2. raw_results (kolom aditif; pemicu append-only tetap berlaku)
ALTER TABLE raw_results ADD COLUMN tool_name TEXT; -- Nama alat yang melaporkan hasil ini
ALTER TABLE raw_results ADD COLUMN finding_type TEXT CHECK (finding_type IS NULL OR finding_type IN ('code','web','dependency','desktop_artifact','configuration')); -- Jenis hasil menurut importer
ALTER TABLE raw_results ADD COLUMN reported_confidence TEXT CHECK (reported_confidence IS NULL OR reported_confidence IN ('high','medium','low')); -- Keyakinan menurut ALAT (bukan validasi manusia)
ALTER TABLE raw_results ADD COLUMN tool_status TEXT CHECK (tool_status IS NULL OR tool_status IN ('suppressed','pass','notApplicable')); -- Status alat yang membuat hasil bukan temuan
ALTER TABLE raw_results ADD COLUMN secret_masked INTEGER NOT NULL DEFAULT 0 CHECK (secret_masked IN (0, 1)); -- 1 = nilai rahasia disamarkan saat impor
ALTER TABLE raw_results ADD COLUMN details_json TEXT CHECK (details_json IS NULL OR json_valid(details_json)); -- Field ternormalisasi: judul, snippet, paket, web, CWE, ID kerentanan

-- ------------------------------------------------ 3. findings (kolom aditif)
ALTER TABLE findings ADD COLUMN asset_id TEXT REFERENCES assets(id) ON DELETE SET NULL; -- Aset terdampak
ALTER TABLE findings ADD COLUMN reported_confidence TEXT CHECK (reported_confidence IS NULL OR reported_confidence IN ('high','medium','low')); -- Keyakinan tertinggi menurut alat
CREATE INDEX ix_findings_project_asset ON findings(project_id, asset_id);
CREATE INDEX ix_findings_project_seen ON findings(project_id, first_seen_at);

-- ------------------------------------------------ 4. finding_raw_results
CREATE TABLE finding_raw_results_new (
  finding_id       TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  raw_result_id    TEXT NOT NULL REFERENCES raw_results(id) ON DELETE CASCADE, -- Hasil mentah pembentuk
  correlation_rule TEXT NOT NULL CHECK (correlation_rule IN ('primary','location_cwe','package_vuln','alert_instance','semantic_similarity','manual')), -- Alasan penggabungan
  linked_at        TEXT NOT NULL,                          -- Waktu ditautkan
  linked_by        TEXT REFERENCES users(id),              -- NULL = otomatis oleh normalizer
  unlinked_at      TEXT,                                   -- Diisi saat korelasi dipisahkan (riwayat tetap)
  unlinked_by      TEXT REFERENCES users(id),              -- Pemisah korelasi
  PRIMARY KEY (finding_id, raw_result_id, linked_at)
) STRICT, WITHOUT ROWID;
INSERT INTO finding_raw_results_new SELECT finding_id, raw_result_id, correlation_rule, linked_at, linked_by, unlinked_at, unlinked_by FROM finding_raw_results;
DROP TABLE finding_raw_results;
ALTER TABLE finding_raw_results_new RENAME TO finding_raw_results;
CREATE UNIQUE INDEX ux_raw_result_active_link ON finding_raw_results(raw_result_id) WHERE unlinked_at IS NULL;
CREATE TRIGGER trg_frr_only_unlink BEFORE UPDATE ON finding_raw_results
WHEN NEW.finding_id IS NOT OLD.finding_id OR NEW.raw_result_id IS NOT OLD.raw_result_id
  OR NEW.correlation_rule IS NOT OLD.correlation_rule OR NEW.linked_at IS NOT OLD.linked_at
  OR OLD.unlinked_at IS NOT NULL
BEGIN SELECT RAISE(ABORT, 'korelasi hanya dapat dipisahkan, tidak diubah'); END;

-- ------------------------------------------------ 5. cwe_mappings
CREATE TABLE cwe_mappings_new (
  finding_id  TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  cwe_id      INTEGER NOT NULL CHECK (cwe_id > 0),         -- Nomor CWE (nama dari cwe_entries bila katalog sudah dimuat)
  source      TEXT NOT NULL CHECK (source IN ('tool','normalizer','analyst')), -- Siapa yang memetakan
  is_primary  INTEGER NOT NULL DEFAULT 0 CHECK (is_primary IN (0, 1)), -- CWE utama untuk tampilan dan fingerprint
  mapped_at   TEXT NOT NULL,                               -- Waktu dipetakan
  PRIMARY KEY (finding_id, cwe_id, source)
) STRICT, WITHOUT ROWID;
INSERT INTO cwe_mappings_new SELECT finding_id, cwe_id, source, is_primary, mapped_at FROM cwe_mappings;
DROP TABLE cwe_mappings;
ALTER TABLE cwe_mappings_new RENAME TO cwe_mappings;
CREATE INDEX ix_cwe_mappings_cwe ON cwe_mappings(cwe_id);

-- ------------------------------------------------ 6. validation_decisions
CREATE TABLE validation_decisions_new (
  id                      TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id              TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  status                  TEXT NOT NULL CHECK (status IN ('not_validated','under_review','confirmed','false_positive','duplicate','needs_more_evidence','risk_accepted','not_applicable','fixed_verified')), -- Keputusan analis
  reason                  TEXT NOT NULL CHECK (length(trim(reason)) >= 3), -- Justifikasi wajib (panjang minimum per status ditegakkan Domain)
  decided_by              TEXT NOT NULL REFERENCES users(id), -- Pengambil keputusan (selalu manusia)
  decided_at              TEXT NOT NULL,                  -- Waktu keputusan
  ai_analysis_seen_id     TEXT REFERENCES ai_analyses(id), -- Hipotesis yang terlihat saat memutuskan
  bulk_batch_id           TEXT,                           -- ID batch bila validasi massal
  supersedes_id           TEXT REFERENCES validation_decisions(id), -- Keputusan sebelumnya yang digantikan
  review_due_at           TEXT,                           -- Wajib untuk risk_accepted
  decision_owner          TEXT,                           -- Pemberi keputusan penerimaan risiko
  duplicate_of_finding_id TEXT REFERENCES findings(id),   -- Temuan utama bila status duplicate
  CHECK (status <> 'risk_accepted' OR (review_due_at IS NOT NULL AND decision_owner IS NOT NULL)),
  CHECK (status <> 'duplicate' OR duplicate_of_finding_id IS NOT NULL),
  CHECK (status = 'duplicate' OR duplicate_of_finding_id IS NULL),
  CHECK (duplicate_of_finding_id IS NOT finding_id)
) STRICT;
-- Keputusan risk_accepted lama tidak menyimpan pemberi keputusan; ditandai eksplisit, bukan dikarang.
INSERT INTO validation_decisions_new (id, finding_id, status, reason, decided_by, decided_at, ai_analysis_seen_id,
  bulk_batch_id, supersedes_id, review_due_at, decision_owner)
SELECT id, finding_id, status, reason, decided_by, decided_at, ai_analysis_seen_id, bulk_batch_id, supersedes_id,
  review_due_at, CASE WHEN status = 'risk_accepted' THEN '(tidak tercatat sebelum migrasi 0002)' END
FROM validation_decisions;
DROP TABLE validation_decisions;
ALTER TABLE validation_decisions_new RENAME TO validation_decisions;
CREATE INDEX ix_validation_finding_time ON validation_decisions(finding_id, decided_at);
CREATE INDEX ix_validation_duplicate_of ON validation_decisions(duplicate_of_finding_id) WHERE duplicate_of_finding_id IS NOT NULL;
CREATE TRIGGER trg_validation_no_update BEFORE UPDATE ON validation_decisions
BEGIN SELECT RAISE(ABORT, 'validation_decisions bersifat append-only'); END;
CREATE TRIGGER trg_purge_validation BEFORE DELETE ON validation_decisions WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_validation_duplicate_same_project BEFORE INSERT ON validation_decisions
WHEN NEW.duplicate_of_finding_id IS NOT NULL
  AND (SELECT project_id FROM findings WHERE id = NEW.duplicate_of_finding_id) IS NOT (SELECT project_id FROM findings WHERE id = NEW.finding_id)
BEGIN SELECT RAISE(ABORT, 'temuan utama duplikat harus berada di proyek yang sama'); END;

-- ------------------------------------------------ pemicu dan view yang dibuat ulang
CREATE TRIGGER trg_risk_requires_confirmed BEFORE INSERT ON risk_scores
WHEN (SELECT status FROM validation_decisions WHERE id = NEW.decision_id) NOT IN ('confirmed','fixed_verified')
  OR (SELECT finding_id FROM validation_decisions WHERE id = NEW.decision_id) IS NOT NEW.finding_id
BEGIN SELECT RAISE(ABORT, 'skor prioritas hanya untuk temuan terkonfirmasi'); END;

CREATE VIEW v_finding_current_validation AS
SELECT f.id AS finding_id,
       COALESCE(d.status, 'not_validated') AS status,
       d.id AS decision_id, d.decided_at, d.decided_by, d.duplicate_of_finding_id
FROM findings f
LEFT JOIN validation_decisions d
  ON d.id = (SELECT d2.id FROM validation_decisions d2
             WHERE d2.finding_id = f.id
             ORDER BY d2.decided_at DESC, d2.id DESC LIMIT 1);

CREATE VIEW v_finding_provenance AS
SELECT fr.finding_id, r.id AS raw_result_id, r.json_pointer, r.rule_id, r.location_uri, r.start_line,
       s.id AS source_id, s.original_filename, s.sha256 AS source_sha256, s.tool_name, s.tool_version,
       s.assessment_id, fr.correlation_rule, r.tool_name AS result_tool, r.reported_severity,
       r.reported_confidence, s.detected_format, fr.linked_at
FROM finding_raw_results fr
JOIN raw_results r ON r.id = fr.raw_result_id
JOIN assessment_sources s ON s.id = r.source_id
WHERE fr.unlinked_at IS NULL;
