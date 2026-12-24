-- cybernalar:foreign_keys=off
-- 0005 — Format impor alat 0.2.0 (kontrak IPC 1.3, docs/18).
-- Dibuat oleh scripts/db/gen_0005_import_formats.py; jangan disunting manual.
--
-- Perubahan: CHECK assessment_sources.detected_format menerima format baru (Gitleaks, Grype, pip-audit, npm audit, KICS, Hadolint, ModelScan, ModelAudit, Nuclei, promptfoo, CycloneDX (SBOM/VDR/VEX), garak, Burp Suite Professional, Nessus, OpenVAS / Greenbone, OWASP Dependency-Check).
-- SQLite tidak dapat mengubah CHECK, jadi tabel dibangun ulang dengan prosedur 12 langkah (seperti 0002).
-- Kolom, indeks, trigger, dan view disalin dari skema 0004 apa adanya; hanya daftar format yang berubah.
-- Data tidak diubah.

DROP VIEW v_finding_provenance;

CREATE TABLE assessment_sources_new (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  assessment_id      TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen tujuan impor
  asset_id           TEXT REFERENCES assets(id) ON DELETE SET NULL, -- Aset yang dinilai oleh laporan ini
  original_filename  TEXT NOT NULL,                        -- Nama berkas asli (hanya tampilan; tidak dipakai sebagai path)
  stored_path        TEXT NOT NULL,                        -- Path relatif berbasis isi di workspace
  sha256             TEXT NOT NULL CHECK (length(sha256) = 64), -- Hash berkas asli
  size_bytes         INTEGER NOT NULL CHECK (size_bytes > 0), -- Ukuran berkas
  detected_format    TEXT NOT NULL DEFAULT 'unknown' CHECK (detected_format IN ('sarif-2.1.0','semgrep-json','bandit-json','trivy-json','osv-json','zap-json','gitleaks-json','grype-json','pip-audit-json','npm-audit-json','kics-json','hadolint-json','modelscan-json','modelaudit-json','nuclei-jsonl','promptfoo-json','cyclonedx-json','garak-hitlog','burp-xml','nessus-xml','openvas-xml','dependency-check-json','unknown')), -- Format terdeteksi engine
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
INSERT INTO assessment_sources_new (id, assessment_id, asset_id, original_filename, stored_path, sha256, size_bytes, detected_format, support_level, tool_name, tool_version, parser_version, engine_version, engine_job_id, processing_status, failure_reason, raw_count, in_scope_count, quarantined_count, new_finding_count, merged_finding_count, warnings_json, imported_by, imported_at, finished_at, withdrawn_at)
SELECT id, assessment_id, asset_id, original_filename, stored_path, sha256, size_bytes, detected_format, support_level, tool_name, tool_version, parser_version, engine_version, engine_job_id, processing_status, failure_reason, raw_count, in_scope_count, quarantined_count, new_finding_count, merged_finding_count, warnings_json, imported_by, imported_at, finished_at, withdrawn_at
FROM assessment_sources;
DROP TABLE assessment_sources;
ALTER TABLE assessment_sources_new RENAME TO assessment_sources;
CREATE INDEX ix_assessment_sources_sha ON assessment_sources(sha256);
CREATE UNIQUE INDEX ux_sources_active_file ON assessment_sources(assessment_id, sha256)
  WHERE processing_status NOT IN ('failed','cancelled') AND withdrawn_at IS NULL;
CREATE INDEX ix_assessment_sources_assessment ON assessment_sources(assessment_id, imported_at);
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
CREATE VIEW v_finding_provenance AS
SELECT fr.finding_id, r.id AS raw_result_id, r.json_pointer, r.rule_id, r.location_uri, r.start_line,
       s.id AS source_id, s.original_filename, s.sha256 AS source_sha256, s.tool_name, s.tool_version,
       s.assessment_id, fr.correlation_rule, r.tool_name AS result_tool, r.reported_severity,
       r.reported_confidence, s.detected_format, fr.linked_at
FROM finding_raw_results fr
JOIN raw_results r ON r.id = fr.raw_result_id
JOIN assessment_sources s ON s.id = r.source_id
WHERE fr.unlinked_at IS NULL;
