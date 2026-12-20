-- cybernalar:foreign_keys=off
-- 0003 — AI Intelligence Engine (ADR-0020, ADR-0021, 2026-12-20).
--
-- Perubahan:
-- 1. ai_models     : peran llm_analyst (analisis temuan berbasis bukti).
-- 2. cloud_consents: tujuan analysis.
-- 3. ai_analyses   : jenis finding_analysis, correlation_review, assessment_summary; subjek asesmen atau pasangan
--                    temuan; keluaran terstruktur, laporan grounding, pemakaian, retrieval, versi prompt, snapshot
--                    basis pengetahuan; nomor versi per subjek dan rujukan ke analisis yang digantikan.
--                    explanation_method 'evidence_citation' = label disertai kutipan bukti yang lolos grounding.
-- 4. ai_analysis_references: rujukan basis pengetahuan yang diberikan ke model (sumber, versi, lisensi, dikutip).
-- 5. ai_analysis_reviews / ai_review_items: tinjauan manusia atas analisis AI (diterima/ditolak/perlu revisi) dan
--                    konfirmasi per butir bukti/inferensi. Tinjauan TIDAK mengubah status validasi temuan.
-- 6. priority_rankings / priority_ranking_items: peringkat kontekstual (TOPSIS, prio-v1, severity) yang dibekukan
--                    beserta bobot, kriteria, dan penjelasan per temuan.
-- 7. assets.criticality: kekritisan/dampak bisnis aset (1-5) yang dinilai analis, kriteria prioritas.
-- Semua tabel baru append-only.

DROP VIEW v_finding_latest_hypothesis;
-- Pemicu yang merujuk tabel yang dibangun ulang dihapus dulu; RENAME mem-parse ulang pemicu dan gagal bila
-- tabel rujukannya sedang tidak ada. Semuanya dibuat ulang di bawah.
DROP TRIGGER trg_remote_model_needs_consent;
DROP TRIGGER trg_consent_valid;
DROP TRIGGER trg_ai_attr_kind;

-- ------------------------------------------------ 1. ai_models
CREATE TABLE ai_models_new (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  name             TEXT NOT NULL,                          -- Nama model, mis. qwen3:4b
  version          TEXT NOT NULL,                          -- Versi/tag atau digest
  kind             TEXT NOT NULL CHECK (kind IN ('xai_vd_classifier','embedding','llm_narrator','llm_judge','llm_analyst')), -- Peran model
  provider         TEXT NOT NULL CHECK (provider IN ('local_engine','ollama','openai_compatible','9router')), -- Penyedia
  locality         TEXT NOT NULL CHECK (locality IN ('local','remote')), -- remote = data dapat keluar perangkat
  endpoint_host    TEXT,                                   -- Host endpoint (tanpa kredensial)
  credential_ref   TEXT,                                   -- Nama entri penyimpan kredensial; BUKAN kunci API
  artifact_sha256  TEXT CHECK (artifact_sha256 IS NULL OR length(artifact_sha256) = 64), -- Hash berkas model lokal
  enabled          INTEGER NOT NULL DEFAULT 0 CHECK (enabled IN (0, 1)), -- Model aktif
  registered_at    TEXT NOT NULL,                          -- Waktu didaftarkan
  UNIQUE (name, version, provider),
  CHECK (provider <> 'local_engine' OR (locality = 'local' AND artifact_sha256 IS NOT NULL)),
  CHECK (provider NOT IN ('openai_compatible','9router') OR locality = 'remote'),
  CHECK (provider <> 'ollama' OR locality = 'remote' OR name NOT LIKE '%-cloud' AND name NOT LIKE '%:cloud')
) STRICT;
INSERT INTO ai_models_new SELECT id, name, version, kind, provider, locality, endpoint_host, credential_ref,
  artifact_sha256, enabled, registered_at FROM ai_models;
DROP TABLE ai_models;
ALTER TABLE ai_models_new RENAME TO ai_models;

-- ------------------------------------------------ 2. cloud_consents
CREATE TABLE cloud_consents_new (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id         TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek yang mengizinkan
  model_id           TEXT NOT NULL REFERENCES ai_models(id), -- Model jarak jauh yang diizinkan
  purpose            TEXT NOT NULL CHECK (purpose IN ('narration','judge_baseline','embedding','analysis')), -- Tujuan
  data_categories    TEXT NOT NULL CHECK (json_valid(data_categories)), -- Larik JSON kategori data yang boleh dikirim
  redaction_profile  TEXT NOT NULL CHECK (redaction_profile IN ('strict','standard')), -- Profil redaksi
  granted_by         TEXT NOT NULL REFERENCES users(id),   -- Pemberi persetujuan
  granted_at         TEXT NOT NULL,                        -- Waktu persetujuan
  expires_at         TEXT NOT NULL,                        -- Kedaluwarsa (wajib)
  revoked_at         TEXT,                                 -- Dicabut
  CHECK (expires_at > granted_at)
) STRICT;
INSERT INTO cloud_consents_new SELECT id, project_id, model_id, purpose, data_categories, redaction_profile,
  granted_by, granted_at, expires_at, revoked_at FROM cloud_consents;
DROP TABLE cloud_consents;
ALTER TABLE cloud_consents_new RENAME TO cloud_consents;

-- ------------------------------------------------ 3. ai_analyses
CREATE TABLE ai_analyses_new (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id          TEXT REFERENCES findings(id) ON DELETE CASCADE, -- Temuan yang dianalisis
  related_finding_id  TEXT REFERENCES findings(id) ON DELETE CASCADE, -- Temuan kedua (correlation_review)
  assessment_id       TEXT REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen (assessment_summary)
  model_id            TEXT NOT NULL REFERENCES ai_models(id), -- Model yang dipakai
  analysis_kind       TEXT NOT NULL CHECK (analysis_kind IN ('hypothesis','narration','judge_baseline',
                        'finding_analysis','correlation_review','assessment_summary')), -- Jenis analisis
  status              TEXT NOT NULL CHECK (status IN ('completed','failed')), -- Hasil eksekusi
  label               TEXT CHECK (label IS NULL OR label IN ('likely_true_positive','likely_false_positive','insufficient_evidence','out_of_model_scope')), -- Label hipotesis
  score               REAL CHECK (score IS NULL OR (score >= 0 AND score <= 1)), -- Skor terkalibrasi (XAI-VD)
  calibrated          INTEGER NOT NULL DEFAULT 0 CHECK (calibrated IN (0, 1)), -- 1 = skor terkalibrasi
  abstained           INTEGER NOT NULL DEFAULT 0 CHECK (abstained IN (0, 1)), -- 1 = model menolak memutuskan
  explanation_method  TEXT NOT NULL DEFAULT 'none' CHECK (explanation_method IN ('shap','lime','shap+lime','evidence_citation','none')), -- Dasar penjelasan
  narration_text      TEXT,                                -- Ringkasan model (bukan bukti)
  output_json         TEXT CHECK (output_json IS NULL OR json_valid(output_json)), -- Keluaran terstruktur setelah grounding
  grounding_json      TEXT CHECK (grounding_json IS NULL OR json_valid(grounding_json)), -- Laporan grounding
  usage_json          TEXT CHECK (usage_json IS NULL OR json_valid(usage_json)), -- Token dan latensi
  retrieval_json      TEXT CHECK (retrieval_json IS NULL OR json_valid(retrieval_json)), -- Pengaturan retrieval
  prompt_version      TEXT,                                -- Versi templat prompt
  prompt_sha256       TEXT CHECK (prompt_sha256 IS NULL OR length(prompt_sha256) = 64), -- Hash templat prompt
  kb_snapshot_id      TEXT,                                -- Snapshot basis pengetahuan yang dipakai
  input_fingerprint   TEXT NOT NULL CHECK (length(input_fingerprint) = 64), -- Hash masukan untuk reproduksi
  seed                INTEGER,                             -- Seed
  engine_version      TEXT NOT NULL,                       -- Versi engine
  data_left_device    INTEGER NOT NULL DEFAULT 0 CHECK (data_left_device IN (0, 1)), -- 1 bila dikirim ke penyedia jarak jauh
  consent_id          TEXT REFERENCES cloud_consents(id),  -- Persetujuan yang dipakai
  error_code          TEXT,                                -- Kode galat bila gagal
  version_no          INTEGER NOT NULL DEFAULT 1 CHECK (version_no >= 1), -- Versi ke-n untuk subjek dan jenis yang sama
  supersedes_id       TEXT REFERENCES ai_analyses(id),     -- Analisis sebelumnya untuk subjek yang sama
  created_at          TEXT NOT NULL,                       -- Waktu dibuat
  CHECK (data_left_device = 0 OR consent_id IS NOT NULL),
  CHECK (label NOT IN ('likely_true_positive','likely_false_positive') OR explanation_method <> 'none'),
  CHECK (analysis_kind <> 'narration' OR label IS NULL),
  CHECK (label IS NULL OR analysis_kind IN ('hypothesis','judge_baseline','finding_analysis')),
  CHECK (status = 'completed' OR error_code IS NOT NULL),
  CHECK (CASE analysis_kind
           WHEN 'assessment_summary' THEN assessment_id IS NOT NULL
           WHEN 'correlation_review' THEN finding_id IS NOT NULL AND related_finding_id IS NOT NULL
           ELSE finding_id IS NOT NULL END)
) STRICT;
INSERT INTO ai_analyses_new (id, finding_id, model_id, analysis_kind, status, label, score, calibrated, abstained,
  explanation_method, narration_text, input_fingerprint, seed, engine_version, data_left_device, consent_id, error_code, created_at)
SELECT id, finding_id, model_id, analysis_kind, status, label, score, calibrated, abstained, explanation_method,
  narration_text, input_fingerprint, seed, engine_version, data_left_device, consent_id, error_code, created_at FROM ai_analyses;
DROP TABLE ai_analyses;
ALTER TABLE ai_analyses_new RENAME TO ai_analyses;
CREATE INDEX ix_ai_analyses_finding ON ai_analyses(finding_id, created_at);
CREATE INDEX ix_ai_analyses_assessment ON ai_analyses(assessment_id, created_at);

CREATE TRIGGER trg_ai_analyses_no_update BEFORE UPDATE ON ai_analyses
BEGIN SELECT RAISE(ABORT, 'ai_analyses bersifat append-only'); END;
CREATE TRIGGER trg_purge_ai BEFORE DELETE ON ai_analyses WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_remote_model_needs_consent BEFORE INSERT ON ai_analyses
WHEN (SELECT locality FROM ai_models WHERE id = NEW.model_id) = 'remote' AND NEW.data_left_device = 0
BEGIN SELECT RAISE(ABORT, 'model jarak jauh harus ditandai data_left_device = 1'); END;
CREATE TRIGGER trg_consent_valid BEFORE INSERT ON ai_analyses
WHEN NEW.consent_id IS NOT NULL AND NOT EXISTS (
  SELECT 1 FROM cloud_consents c
  WHERE c.id = NEW.consent_id AND c.model_id = NEW.model_id AND c.revoked_at IS NULL AND c.expires_at > NEW.created_at
    AND c.project_id = COALESCE(
      (SELECT project_id FROM findings WHERE id = NEW.finding_id),
      (SELECT project_id FROM assessments WHERE id = NEW.assessment_id)))
BEGIN SELECT RAISE(ABORT, 'persetujuan cloud tidak berlaku untuk proyek/model ini'); END;

CREATE TRIGGER trg_ai_attr_kind BEFORE INSERT ON ai_attributions
WHEN (SELECT analysis_kind FROM ai_analyses WHERE id = NEW.analysis_id) <> 'hypothesis'
BEGIN SELECT RAISE(ABORT, 'atribusi hanya untuk analisis hipotesis'); END;

CREATE VIEW v_finding_latest_hypothesis AS
SELECT f.id AS finding_id, a.id AS analysis_id, a.label, a.score, a.abstained, a.model_id, a.created_at
FROM findings f
LEFT JOIN ai_analyses a
  ON a.id = (SELECT a2.id FROM ai_analyses a2
             WHERE a2.finding_id = f.id AND a2.analysis_kind IN ('hypothesis','finding_analysis') AND a2.status = 'completed'
             ORDER BY a2.created_at DESC, a2.id DESC LIMIT 1);

-- ------------------------------------------------ 4. rujukan analisis
CREATE TABLE ai_analysis_references (
  analysis_id     TEXT NOT NULL REFERENCES ai_analyses(id) ON DELETE CASCADE, -- Analisis
  ref_id          TEXT NOT NULL CHECK (ref_id GLOB 'R[0-9]*'), -- ID di prompt (R1..Rn)
  chunk_id        TEXT NOT NULL,                          -- ID potongan basis pengetahuan
  source_id       TEXT NOT NULL,                          -- Sumber, mis. mitre-cwe
  source_version  TEXT NOT NULL,                          -- Versi snapshot sumber
  title           TEXT NOT NULL,                          -- Judul dokumen
  section         TEXT NOT NULL DEFAULT '',               -- Jalur judul bagian
  uri             TEXT NOT NULL,                          -- Tautan publik
  license         TEXT NOT NULL,                          -- Lisensi sumber
  score           REAL,                                   -- Skor retrieval
  cited           INTEGER NOT NULL CHECK (cited IN (0, 1)), -- 1 = dikutip model dan lolos grounding
  PRIMARY KEY (analysis_id, ref_id)
) STRICT, WITHOUT ROWID;
CREATE TRIGGER trg_ai_refs_no_update BEFORE UPDATE ON ai_analysis_references
BEGIN SELECT RAISE(ABORT, 'ai_analysis_references bersifat append-only'); END;

-- ------------------------------------------------ 5. tinjauan manusia atas analisis AI
CREATE TABLE ai_analysis_reviews (
  id           TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  analysis_id  TEXT NOT NULL REFERENCES ai_analyses(id) ON DELETE CASCADE, -- Analisis yang ditinjau
  verdict      TEXT NOT NULL CHECK (verdict IN ('accepted','rejected','needs_revision')), -- Putusan peninjau
  note         TEXT NOT NULL DEFAULT '',                -- Catatan analis
  reviewed_by  TEXT NOT NULL REFERENCES users(id),      -- Peninjau (selalu manusia)
  reviewed_at  TEXT NOT NULL,                           -- Waktu tinjauan
  CHECK (verdict = 'accepted' OR length(trim(note)) >= 10)
) STRICT;
CREATE INDEX ix_ai_reviews_analysis ON ai_analysis_reviews(analysis_id, reviewed_at);
CREATE TABLE ai_review_items (
  review_id  TEXT NOT NULL REFERENCES ai_analysis_reviews(id) ON DELETE CASCADE, -- Tinjauan
  item_path  TEXT NOT NULL CHECK (length(item_path) <= 80), -- Butir, mis. observed_evidence[0]
  verdict    TEXT NOT NULL CHECK (verdict IN ('agree','disagree','unsure')), -- Konfirmasi butir
  note       TEXT,                                        -- Catatan per butir
  PRIMARY KEY (review_id, item_path)
) STRICT, WITHOUT ROWID;
CREATE TRIGGER trg_ai_reviews_no_update BEFORE UPDATE ON ai_analysis_reviews
BEGIN SELECT RAISE(ABORT, 'ai_analysis_reviews bersifat append-only'); END;
CREATE TRIGGER trg_ai_review_items_no_update BEFORE UPDATE ON ai_review_items
BEGIN SELECT RAISE(ABORT, 'ai_review_items bersifat append-only'); END;

-- ------------------------------------------------ 6. peringkat prioritas kontekstual
CREATE TABLE priority_rankings (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id         TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  assessment_id      TEXT REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen (NULL = seluruh proyek)
  method             TEXT NOT NULL CHECK (method IN ('topsis','prio_v1','severity_only')), -- Metode
  method_version     TEXT NOT NULL,                      -- Mis. topsis-v1
  weighting          TEXT NOT NULL CHECK (weighting IN ('equal','entropy','ahp','custom')), -- Skema bobot
  weights_json       TEXT NOT NULL CHECK (json_valid(weights_json)), -- Bobot per kriteria
  criteria_json      TEXT NOT NULL CHECK (json_valid(criteria_json)), -- Kriteria dipakai, dibuang, variansi
  missing_strategy   TEXT NOT NULL CHECK (missing_strategy IN ('mean','worst','best')), -- Penanganan data hilang
  use_ai_hypothesis  INTEGER NOT NULL CHECK (use_ai_hypothesis IN (0, 1)), -- Hipotesis AI dipakai di keyakinan bukti
  sensitivity_json   TEXT CHECK (sensitivity_json IS NULL OR json_valid(sensitivity_json)), -- Analisis sensitivitas
  excluded_json      TEXT NOT NULL CHECK (json_valid(excluded_json)), -- Temuan dikecualikan dan alasannya
  item_count         INTEGER NOT NULL CHECK (item_count >= 0), -- Jumlah temuan diperingkat
  engine_version     TEXT NOT NULL,                      -- Versi engine
  created_by         TEXT NOT NULL REFERENCES users(id), -- Pembuat
  created_at         TEXT NOT NULL                       -- Waktu dihitung
) STRICT;
CREATE INDEX ix_priority_rankings_project ON priority_rankings(project_id, created_at);
CREATE TABLE priority_ranking_items (
  ranking_id          TEXT NOT NULL REFERENCES priority_rankings(id) ON DELETE CASCADE, -- Peringkat
  finding_id          TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  rank                INTEGER NOT NULL CHECK (rank >= 1),  -- Posisi (1 = tertinggi)
  score               REAL NOT NULL,                       -- Closeness TOPSIS / skor prio-v1 / severity
  technical_severity  REAL,                                -- Severity teknis, ditampilkan terpisah
  components_json     TEXT NOT NULL CHECK (json_valid(components_json)), -- Nilai, bobot, imputasi per kriteria
  why_json            TEXT NOT NULL CHECK (json_valid(why_json)), -- Kriteria yang menaikkan/menahan
  PRIMARY KEY (ranking_id, finding_id)
) STRICT, WITHOUT ROWID;
CREATE TRIGGER trg_priority_rankings_no_update BEFORE UPDATE ON priority_rankings
BEGIN SELECT RAISE(ABORT, 'priority_rankings bersifat append-only'); END;
CREATE TRIGGER trg_priority_items_no_update BEFORE UPDATE ON priority_ranking_items
BEGIN SELECT RAISE(ABORT, 'priority_ranking_items bersifat append-only'); END;

-- ------------------------------------------------ 7. kekritisan aset (kriteria prioritas C3)
ALTER TABLE assets ADD COLUMN criticality INTEGER CHECK (criticality IS NULL OR criticality BETWEEN 1 AND 5); -- Kekritisan/dampak bisnis menurut analis (1-5)
