-- CyberNalar · migrasi 0001 · skema awal
-- Basis data: SQLite >= 3.37 (tabel STRICT). Satu berkas per workspace.
-- Aplikasi wajib menjalankan per koneksi:
--   PRAGMA foreign_keys = ON;  PRAGMA journal_mode = WAL;  PRAGMA busy_timeout = 5000;
-- Konvensi:
--   * id TEXT = UUIDv7 kanonis (36 karakter, terurut waktu).
--   * Waktu TEXT = ISO-8601 UTC "YYYY-MM-DDTHH:MM:SS(.fff)Z"; tanggal TEXT = "YYYY-MM-DD".
--   * Tabel provenance dan riwayat bersifat append-only (dijaga pemicu).
--   * Penghapusan permanen hanya lewat transaksi purge (purge_guard.allow_purge = 1).
--   * Tidak ada kata sandi atau kunci API di basis data; hanya nama referensi ke penyimpan kredensial OS.
-- Komentar "--" di ujung baris kolom adalah sumber kamus data (dibaca tools/gen_data_dictionary.py).

CREATE TABLE schema_migrations (
  version     INTEGER PRIMARY KEY,                       -- Nomor migrasi berurutan
  name        TEXT    NOT NULL,                          -- Nama berkas migrasi
  checksum    TEXT    NOT NULL CHECK (length(checksum) = 64), -- SHA-256 isi berkas migrasi
  applied_at  TEXT    NOT NULL                           -- Waktu migrasi diterapkan (UTC)
) STRICT;

CREATE TABLE purge_guard (
  singleton   INTEGER PRIMARY KEY CHECK (singleton = 1), -- Selalu 1; tabel satu baris
  allow_purge INTEGER NOT NULL DEFAULT 0 CHECK (allow_purge IN (0, 1)) -- 1 hanya di dalam transaksi purge yang dikonfirmasi pengguna
) STRICT;
INSERT INTO purge_guard (singleton, allow_purge) VALUES (1, 0);

-- ---------------------------------------------------------------- identitas dan workspace
CREATE TABLE users (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  display_name     TEXT NOT NULL CHECK (length(display_name) BETWEEN 1 AND 120), -- Nama operator untuk atribusi audit
  os_account_hash  TEXT NOT NULL UNIQUE CHECK (length(os_account_hash) = 64), -- SHA-256 dari SID/UID akun OS + salt workspace; bukan nama akun
  role             TEXT NOT NULL DEFAULT 'analyst' CHECK (role IN ('analyst','reviewer','viewer')), -- Peran; MVP hanya analyst, lainnya Direncanakan
  is_active        INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0, 1)), -- 0 = dinonaktifkan; baris tidak pernah dihapus agar audit utuh
  created_at       TEXT NOT NULL                          -- Waktu dibuat (UTC)
) STRICT;

CREATE TABLE workspaces (
  id                    TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  singleton             INTEGER NOT NULL DEFAULT 1 UNIQUE CHECK (singleton = 1), -- Satu workspace per berkas basis data (isolasi workspace)
  name                  TEXT NOT NULL,                     -- Nama workspace
  root_path             TEXT NOT NULL,                     -- Folder akar workspace (absolut, ternormalisasi)
  offline_mode          INTEGER NOT NULL DEFAULT 1 CHECK (offline_mode IN (0, 1)), -- 1 = tidak ada akses jaringan kecuali dinyatakan
  retention_days        INTEGER CHECK (retention_days IS NULL OR retention_days >= 30), -- Retensi data proyek yang diarsipkan; NULL = simpan sampai dihapus
  created_by            TEXT NOT NULL REFERENCES users(id), -- Pembuat workspace
  created_at            TEXT NOT NULL                      -- Waktu dibuat (UTC)
) STRICT;

-- ---------------------------------------------------------------- proyek, otorisasi, aset, cakupan
CREATE TABLE projects (
  id             TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  workspace_id   TEXT NOT NULL REFERENCES workspaces(id) ON DELETE CASCADE, -- Workspace pemilik
  name           TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 160), -- Nama proyek (unik per workspace)
  asset_owner    TEXT NOT NULL,                            -- Pemilik aset yang diases
  purpose        TEXT,                                     -- Tujuan asesmen
  status         TEXT NOT NULL DEFAULT 'active' CHECK (status IN ('active','archived')), -- Diarsipkan = baca-saja
  created_by     TEXT NOT NULL REFERENCES users(id),       -- Pembuat
  created_at     TEXT NOT NULL,                            -- Waktu dibuat
  updated_at     TEXT NOT NULL,                            -- Waktu terakhir diubah
  archived_at    TEXT,                                     -- Waktu diarsipkan
  UNIQUE (workspace_id, name),
  CHECK ((status = 'archived') = (archived_at IS NOT NULL))
) STRICT;

CREATE TABLE authorizations (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id         TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek yang diizinkan
  grantor            TEXT NOT NULL CHECK (length(grantor) BETWEEN 1 AND 200), -- Pemberi izin (nama/jabatan)
  document_path      TEXT,                                 -- Lokasi salinan dokumen izin di workspace (relatif)
  document_sha256    TEXT CHECK (document_sha256 IS NULL OR length(document_sha256) = 64), -- Hash dokumen izin
  valid_from         TEXT NOT NULL,                        -- Tanggal mulai berlaku (YYYY-MM-DD)
  valid_until        TEXT NOT NULL,                        -- Tanggal akhir berlaku (YYYY-MM-DD)
  recorded_by        TEXT NOT NULL REFERENCES users(id),   -- Pencatat
  recorded_at        TEXT NOT NULL,                        -- Waktu dicatat
  revoked_at         TEXT,                                 -- Diisi bila izin dicabut
  CHECK (valid_until >= valid_from),
  CHECK ((document_path IS NULL) = (document_sha256 IS NULL))
) STRICT;

CREATE TABLE authorization_assessment_types (
  authorization_id  TEXT NOT NULL REFERENCES authorizations(id) ON DELETE CASCADE, -- Otorisasi
  assessment_type   TEXT NOT NULL CHECK (assessment_type IN ('sast','dast','sca','desktop_artifact','configuration')), -- Jenis asesmen yang diizinkan
  PRIMARY KEY (authorization_id, assessment_type)
) STRICT, WITHOUT ROWID;

CREATE TABLE assets (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id       TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek pemilik
  asset_type       TEXT NOT NULL CHECK (asset_type IN ('source_repository','web_application','api','dependency_manifest','desktop_artifact','configuration')), -- Jenis aset
  name             TEXT NOT NULL,                          -- Nama yang mudah dikenali
  locator          TEXT NOT NULL,                          -- URL repo/path, URL dasar, path manifest, path artefak
  artifact_sha256  TEXT CHECK (artifact_sha256 IS NULL OR length(artifact_sha256) = 64), -- Hash artefak desktop bila ada
  description      TEXT,                                   -- Keterangan
  created_at       TEXT NOT NULL,                          -- Waktu dibuat
  UNIQUE (project_id, asset_type, locator)
) STRICT;

CREATE TABLE assessment_scopes (
  id                TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id        TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  authorization_id  TEXT NOT NULL REFERENCES authorizations(id) ON DELETE CASCADE, -- Otorisasi yang menjadi dasar aturan ini
  asset_id          TEXT REFERENCES assets(id) ON DELETE SET NULL, -- Aset yang dicakup (opsional)
  rule_type         TEXT NOT NULL CHECK (rule_type IN ('include','exclude')), -- Termasuk atau pengecualian
  pattern_kind      TEXT NOT NULL CHECK (pattern_kind IN ('path_glob','url_prefix','host','package','artifact_hash')), -- Cara mencocokkan lokasi hasil
  pattern           TEXT NOT NULL CHECK (length(pattern) BETWEEN 1 AND 2048), -- Pola; divalidasi di Domain sebelum disimpan
  note              TEXT,                                  -- Catatan
  created_at        TEXT NOT NULL                          -- Waktu dibuat
) STRICT;
CREATE INDEX ix_assessment_scopes_project ON assessment_scopes(project_id, rule_type);

-- ---------------------------------------------------------------- asesmen dan sumber impor
CREATE TABLE assessments (
  id           TEXT PRIMARY KEY CHECK (length(id) = 36),   -- UUIDv7
  project_id   TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  name         TEXT NOT NULL,                              -- Nama asesmen (unik per proyek)
  domain       TEXT NOT NULL CHECK (domain IN ('sast','dast','sca','desktop_artifact','configuration','mixed')), -- Domain asesmen
  purpose      TEXT,                                       -- Tujuan, mis. verifikasi perbaikan
  is_verification INTEGER NOT NULL DEFAULT 0 CHECK (is_verification IN (0, 1)), -- 1 = asesmen untuk verifikasi remediasi
  status       TEXT NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','importing','ready','archived')), -- Status siklus
  created_by   TEXT NOT NULL REFERENCES users(id),         -- Pembuat
  created_at   TEXT NOT NULL,                              -- Waktu dibuat
  closed_at    TEXT,                                       -- Waktu diarsipkan
  UNIQUE (project_id, name)
) STRICT;

CREATE TABLE assessment_scope_links (
  assessment_id  TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen
  scope_id       TEXT NOT NULL REFERENCES assessment_scopes(id) ON DELETE CASCADE, -- Aturan cakupan yang berlaku
  PRIMARY KEY (assessment_id, scope_id)
) STRICT, WITHOUT ROWID;

CREATE TABLE assessment_sources (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  assessment_id      TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen tujuan impor
  original_filename  TEXT NOT NULL,                        -- Nama berkas asli (hanya tampilan; tidak dipakai sebagai path)
  stored_path        TEXT NOT NULL,                        -- Path relatif berbasis isi: imports/<sha256[0:2]>/<sha256>
  sha256             TEXT NOT NULL CHECK (length(sha256) = 64), -- Hash berkas asli
  size_bytes         INTEGER NOT NULL CHECK (size_bytes > 0), -- Ukuran berkas
  detected_format    TEXT NOT NULL CHECK (detected_format IN ('sarif-2.1.0','zap-json','trivy-json','osv-json','unknown')), -- Format terdeteksi
  support_level      TEXT NOT NULL CHECK (support_level IN ('L0','L1','L2','L3')), -- Level dukungan importer
  tool_name          TEXT,                                 -- tool.driver.name dari SARIF
  tool_version       TEXT,                                 -- tool.driver.version / semanticVersion
  parser_version     TEXT NOT NULL,                        -- Versi importer di engine
  engine_version     TEXT NOT NULL,                        -- Versi engine Python
  processing_status  TEXT NOT NULL DEFAULT 'queued' CHECK (processing_status IN ('queued','reading','validating','normalizing','correlating','completed','failed','cancelled')), -- Tahap pemrosesan
  failure_reason     TEXT,                                 -- Sebab gagal (mis. JSON path yang tidak valid)
  imported_by        TEXT NOT NULL REFERENCES users(id),   -- Pengimpor
  imported_at        TEXT NOT NULL,                        -- Waktu impor
  withdrawn_at       TEXT,                                 -- Ditarik (tetap tercatat); bukan penghapusan
  UNIQUE (assessment_id, sha256),
  CHECK (support_level <> 'L0' OR processing_status IN ('failed','cancelled'))
) STRICT;
CREATE INDEX ix_assessment_sources_sha ON assessment_sources(sha256);

CREATE TABLE raw_results (
  id                TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  source_id         TEXT NOT NULL REFERENCES assessment_sources(id) ON DELETE CASCADE, -- Berkas impor asal
  json_pointer      TEXT NOT NULL CHECK (json_pointer LIKE '/%'), -- Posisi hasil di berkas asli, mis. /runs/0/results/17 (RFC 6901)
  rule_id           TEXT,                                  -- ruleId dari alat
  reported_level    TEXT,                                  -- level SARIF apa adanya (error/warning/note/none)
  reported_severity TEXT NOT NULL CHECK (reported_severity IN ('critical','high','medium','low','info','none')), -- Severity yang dilaporkan, dipetakan oleh importer
  message           TEXT,                                  -- message.text
  location_uri      TEXT,                                  -- physicalLocation.artifactLocation.uri atau URL
  start_line        INTEGER CHECK (start_line IS NULL OR start_line >= 1), -- region.startLine
  start_column      INTEGER CHECK (start_column IS NULL OR start_column >= 1), -- region.startColumn
  end_line          INTEGER CHECK (end_line IS NULL OR end_line >= start_line), -- region.endLine
  end_column        INTEGER,                               -- region.endColumn
  raw_json          TEXT NOT NULL CHECK (json_valid(raw_json)), -- Objek hasil asli (JSON kanonis) untuk ketertelusuran
  raw_sha256        TEXT NOT NULL CHECK (length(raw_sha256) = 64), -- Hash raw_json kanonis
  scope_decision    TEXT NOT NULL CHECK (scope_decision IN ('in_scope','out_of_scope_quarantined','excluded')), -- Keputusan cakupan saat impor
  created_at        TEXT NOT NULL,                         -- Waktu disimpan
  UNIQUE (source_id, json_pointer)
) STRICT;
CREATE INDEX ix_raw_results_rule ON raw_results(rule_id);

-- ---------------------------------------------------------------- temuan dan korelasi
CREATE TABLE findings (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id          TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  first_assessment_id TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen saat temuan pertama muncul
  display_key         TEXT NOT NULL,                       -- ID tampilan, mis. FND-0142 (unik per proyek)
  fingerprint         TEXT NOT NULL CHECK (length(fingerprint) = 64), -- Kunci korelasi stabil (aturan + CWE + lokasi ternormalisasi)
  finding_type        TEXT NOT NULL CHECK (finding_type IN ('code','web','dependency','desktop_artifact','configuration')), -- Jenis temuan
  title               TEXT NOT NULL,                       -- Judul ternormalisasi
  description         TEXT,                                -- Deskripsi
  primary_location    TEXT,                                -- Lokasi utama (path:baris atau URL)
  reported_severity   TEXT NOT NULL CHECK (reported_severity IN ('critical','high','medium','low','info','none')), -- Severity tertinggi dari hasil mentah aktif
  first_seen_at       TEXT NOT NULL,                       -- Pertama terlihat
  last_seen_at        TEXT NOT NULL,                       -- Terakhir terlihat pada impor
  UNIQUE (project_id, fingerprint),
  UNIQUE (project_id, display_key)
) STRICT;
CREATE INDEX ix_findings_project_sev ON findings(project_id, reported_severity);

CREATE TABLE finding_raw_results (
  finding_id       TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  raw_result_id    TEXT NOT NULL REFERENCES raw_results(id) ON DELETE CASCADE, -- Hasil mentah pembentuk
  correlation_rule TEXT NOT NULL CHECK (correlation_rule IN ('primary','location_cwe','semantic_similarity','manual')), -- Alasan penggabungan
  linked_at        TEXT NOT NULL,                          -- Waktu ditautkan
  linked_by        TEXT REFERENCES users(id),              -- NULL = otomatis oleh normalizer
  unlinked_at      TEXT,                                   -- Diisi saat korelasi dipisahkan (riwayat tetap)
  unlinked_by      TEXT REFERENCES users(id),              -- Pemisah korelasi
  PRIMARY KEY (finding_id, raw_result_id, linked_at)
) STRICT, WITHOUT ROWID;
CREATE UNIQUE INDEX ux_raw_result_active_link ON finding_raw_results(raw_result_id) WHERE unlinked_at IS NULL;

CREATE TABLE finding_evidence (
  id                    TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id            TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  evidence_type         TEXT NOT NULL CHECK (evidence_type IN ('raw_result','code_snippet','http_exchange','attachment','note','tool_log')), -- Jenis bukti
  origin                TEXT NOT NULL CHECK (origin IN ('import','analyst')), -- Asal bukti
  raw_result_id         TEXT REFERENCES raw_results(id) ON DELETE CASCADE, -- Hasil mentah terkait (bila dari impor)
  stored_path           TEXT,                              -- Berkas bukti di workspace (relatif, berbasis isi)
  sha256                TEXT CHECK (sha256 IS NULL OR length(sha256) = 64), -- Hash berkas bukti
  size_bytes            INTEGER CHECK (size_bytes IS NULL OR size_bytes >= 0), -- Ukuran
  media_type            TEXT,                              -- Tipe media terdeteksi dari isi, bukan ekstensi
  summary               TEXT,                              -- Ringkasan untuk kartu bukti
  is_sensitive          INTEGER NOT NULL DEFAULT 0 CHECK (is_sensitive IN (0, 1)), -- 1 = disamarkan secara default (mis. rahasia)
  integrity_status      TEXT NOT NULL DEFAULT 'unverified' CHECK (integrity_status IN ('unverified','verified','failed')), -- Hasil verifikasi hash terakhir
  integrity_checked_at  TEXT,                              -- Waktu verifikasi terakhir
  created_by            TEXT REFERENCES users(id),         -- Pembuat (analis); NULL untuk impor
  created_at            TEXT NOT NULL,                     -- Waktu dibuat
  CHECK (origin <> 'import' OR raw_result_id IS NOT NULL OR stored_path IS NOT NULL),
  CHECK (stored_path IS NULL OR sha256 IS NOT NULL),
  CHECK (origin <> 'analyst' OR created_by IS NOT NULL)
) STRICT;
CREATE INDEX ix_finding_evidence_finding ON finding_evidence(finding_id);

-- ---------------------------------------------------------------- referensi kerentanan dan intel
CREATE TABLE intel_snapshots (
  id            TEXT PRIMARY KEY CHECK (length(id) = 36),  -- UUIDv7
  source        TEXT NOT NULL CHECK (source IN ('cisa_kev','first_epss','mitre_cwe','osv')), -- Sumber data
  version       TEXT NOT NULL,                             -- Versi/tanggal rilis sumber
  retrieved_at  TEXT NOT NULL,                             -- Waktu diunduh/diimpor
  sha256        TEXT NOT NULL CHECK (length(sha256) = 64), -- Hash berkas snapshot
  license       TEXT NOT NULL,                             -- Lisensi data sumber
  record_count  INTEGER NOT NULL CHECK (record_count >= 0), -- Jumlah rekaman
  UNIQUE (source, version)
) STRICT;

CREATE TABLE cwe_entries (
  cwe_id             INTEGER PRIMARY KEY CHECK (cwe_id > 0), -- Nomor CWE
  name               TEXT NOT NULL,                        -- Nama resmi
  abstraction        TEXT,                                 -- Pillar/Class/Base/Variant
  intel_snapshot_id  TEXT NOT NULL REFERENCES intel_snapshots(id) -- Snapshot katalog CWE asal
) STRICT;

CREATE TABLE vulnerability_references (
  id           TEXT PRIMARY KEY CHECK (length(id) = 36),   -- UUIDv7
  scheme       TEXT NOT NULL CHECK (scheme IN ('CVE','GHSA','OSV')), -- Skema pengenal
  external_id  TEXT NOT NULL,                              -- Mis. CVE-2026-33634
  title        TEXT,                                       -- Judul singkat
  UNIQUE (scheme, external_id)
) STRICT;

CREATE TABLE vulnerability_intel (
  vuln_ref_id        TEXT NOT NULL REFERENCES vulnerability_references(id) ON DELETE CASCADE, -- Referensi kerentanan
  intel_snapshot_id  TEXT NOT NULL REFERENCES intel_snapshots(id), -- Snapshot asal nilai
  kev_listed         INTEGER CHECK (kev_listed IS NULL OR kev_listed IN (0, 1)), -- Tercantum di CISA KEV pada snapshot ini
  kev_date_added     TEXT,                                 -- Tanggal masuk KEV
  epss_score         REAL CHECK (epss_score IS NULL OR (epss_score >= 0 AND epss_score <= 1)), -- Probabilitas EPSS
  epss_percentile    REAL CHECK (epss_percentile IS NULL OR (epss_percentile >= 0 AND epss_percentile <= 1)), -- Persentil EPSS
  PRIMARY KEY (vuln_ref_id, intel_snapshot_id)
) STRICT, WITHOUT ROWID;

CREATE TABLE cwe_mappings (
  finding_id  TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  cwe_id      INTEGER NOT NULL REFERENCES cwe_entries(cwe_id), -- CWE
  source      TEXT NOT NULL CHECK (source IN ('tool','normalizer','analyst')), -- Siapa yang memetakan
  is_primary  INTEGER NOT NULL DEFAULT 0 CHECK (is_primary IN (0, 1)), -- CWE utama untuk tampilan dan fingerprint
  mapped_at   TEXT NOT NULL,                               -- Waktu dipetakan
  PRIMARY KEY (finding_id, cwe_id, source)
) STRICT, WITHOUT ROWID;
CREATE INDEX ix_cwe_mappings_cwe ON cwe_mappings(cwe_id);

CREATE TABLE cve_mappings (
  finding_id   TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan (umumnya dependensi)
  vuln_ref_id  TEXT NOT NULL REFERENCES vulnerability_references(id), -- Referensi CVE/GHSA/OSV
  source       TEXT NOT NULL CHECK (source IN ('tool','analyst')), -- Siapa yang memetakan
  mapped_at    TEXT NOT NULL,                              -- Waktu dipetakan
  PRIMARY KEY (finding_id, vuln_ref_id)
) STRICT, WITHOUT ROWID;
CREATE INDEX ix_cve_mappings_vuln ON cve_mappings(vuln_ref_id);

-- ---------------------------------------------------------------- AI
CREATE TABLE ai_models (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  name             TEXT NOT NULL,                          -- Nama model, mis. xai-vd atau llama3.2
  version          TEXT NOT NULL,                          -- Versi/tag
  kind             TEXT NOT NULL CHECK (kind IN ('xai_vd_classifier','embedding','llm_narrator','llm_judge')), -- Peran model
  provider         TEXT NOT NULL CHECK (provider IN ('local_engine','ollama','openai_compatible','9router')), -- Penyedia
  locality         TEXT NOT NULL CHECK (locality IN ('local','remote')), -- remote = data dapat keluar perangkat
  endpoint_host    TEXT,                                   -- Host endpoint (tanpa kredensial)
  credential_ref   TEXT,                                   -- Nama entri di penyimpan kredensial OS; BUKAN kunci API
  artifact_sha256  TEXT CHECK (artifact_sha256 IS NULL OR length(artifact_sha256) = 64), -- Hash berkas model lokal
  enabled          INTEGER NOT NULL DEFAULT 0 CHECK (enabled IN (0, 1)), -- Model aktif
  registered_at    TEXT NOT NULL,                          -- Waktu didaftarkan
  UNIQUE (name, version, provider),
  CHECK (provider <> 'local_engine' OR (locality = 'local' AND artifact_sha256 IS NOT NULL)),
  CHECK (provider NOT IN ('openai_compatible','9router') OR locality = 'remote'),
  CHECK (provider <> 'ollama' OR locality = 'remote' OR name NOT LIKE '%-cloud' AND name NOT LIKE '%:cloud')
) STRICT;

CREATE TABLE cloud_consents (
  id                 TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id         TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek yang mengizinkan
  model_id           TEXT NOT NULL REFERENCES ai_models(id), -- Model jarak jauh yang diizinkan
  purpose            TEXT NOT NULL CHECK (purpose IN ('narration','judge_baseline','embedding')), -- Tujuan pemakaian
  data_categories    TEXT NOT NULL CHECK (json_valid(data_categories)), -- Larik JSON kategori data yang boleh dikirim
  redaction_profile  TEXT NOT NULL CHECK (redaction_profile IN ('strict','standard')), -- Profil redaksi sebelum dikirim
  granted_by         TEXT NOT NULL REFERENCES users(id),   -- Pemberi persetujuan
  granted_at         TEXT NOT NULL,                        -- Waktu persetujuan
  expires_at         TEXT NOT NULL,                        -- Kedaluwarsa (wajib)
  revoked_at         TEXT,                                 -- Dicabut
  CHECK (expires_at > granted_at)
) STRICT;

CREATE TABLE ai_analyses (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id          TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan yang dianalisis
  model_id            TEXT NOT NULL REFERENCES ai_models(id), -- Model yang dipakai
  analysis_kind       TEXT NOT NULL CHECK (analysis_kind IN ('hypothesis','narration','judge_baseline')), -- Jenis analisis
  status              TEXT NOT NULL CHECK (status IN ('completed','failed')), -- Hasil eksekusi
  label               TEXT CHECK (label IS NULL OR label IN ('likely_true_positive','likely_false_positive','insufficient_evidence','out_of_model_scope')), -- Label hipotesis
  score               REAL CHECK (score IS NULL OR (score >= 0 AND score <= 1)), -- Skor terkalibrasi
  calibrated          INTEGER NOT NULL DEFAULT 0 CHECK (calibrated IN (0, 1)), -- 1 = skor terkalibrasi
  abstained           INTEGER NOT NULL DEFAULT 0 CHECK (abstained IN (0, 1)), -- 1 = model menolak memutuskan
  explanation_method  TEXT NOT NULL DEFAULT 'none' CHECK (explanation_method IN ('shap','lime','shap+lime','none')), -- Metode atribusi
  narration_text      TEXT,                                -- Narasi LLM (bukan bukti)
  input_fingerprint   TEXT NOT NULL CHECK (length(input_fingerprint) = 64), -- Hash fitur/masukan untuk reproduksi
  seed                INTEGER,                             -- Seed acak
  engine_version      TEXT NOT NULL,                       -- Versi engine
  data_left_device    INTEGER NOT NULL DEFAULT 0 CHECK (data_left_device IN (0, 1)), -- 1 bila dikirim ke penyedia jarak jauh
  consent_id          TEXT REFERENCES cloud_consents(id),  -- Persetujuan yang dipakai
  error_code          TEXT,                                -- Kode galat bila gagal
  created_at          TEXT NOT NULL,                       -- Waktu dibuat
  CHECK (data_left_device = 0 OR consent_id IS NOT NULL),
  CHECK (label NOT IN ('likely_true_positive','likely_false_positive') OR explanation_method <> 'none'),
  CHECK (analysis_kind <> 'narration' OR label IS NULL),
  CHECK (status = 'completed' OR error_code IS NOT NULL)
) STRICT;
CREATE INDEX ix_ai_analyses_finding ON ai_analyses(finding_id, created_at);

CREATE TABLE ai_attributions (
  analysis_id  TEXT NOT NULL REFERENCES ai_analyses(id) ON DELETE CASCADE, -- Analisis
  method       TEXT NOT NULL CHECK (method IN ('shap','lime')), -- Metode
  rank         INTEGER NOT NULL CHECK (rank >= 1),         -- Urutan kontribusi (1 = terbesar)
  feature      TEXT NOT NULL,                              -- Nama fitur atau token
  weight       REAL NOT NULL,                              -- Nilai kontribusi bertanda
  token_span   TEXT,                                       -- Rentang token LIME "awal:akhir" bila ada
  PRIMARY KEY (analysis_id, method, rank)
) STRICT, WITHOUT ROWID;

-- ---------------------------------------------------------------- validasi manusia
CREATE TABLE validation_decisions (
  id                   TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id           TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  status               TEXT NOT NULL CHECK (status IN ('not_validated','confirmed','false_positive','risk_accepted','needs_more_evidence','not_applicable','fixed_verified')), -- Keputusan
  reason               TEXT NOT NULL CHECK (length(trim(reason)) >= 3), -- Alasan wajib
  decided_by           TEXT NOT NULL REFERENCES users(id), -- Pengambil keputusan (selalu manusia)
  decided_at           TEXT NOT NULL,                      -- Waktu keputusan
  ai_analysis_seen_id  TEXT REFERENCES ai_analyses(id),    -- Hipotesis yang terlihat saat memutuskan (untuk studi bias otomasi)
  bulk_batch_id        TEXT,                               -- ID batch bila validasi massal
  supersedes_id        TEXT REFERENCES validation_decisions(id), -- Keputusan sebelumnya yang digantikan
  review_due_at        TEXT,                               -- Wajib untuk risk_accepted
  CHECK (status <> 'risk_accepted' OR review_due_at IS NOT NULL)
) STRICT;
CREATE INDEX ix_validation_finding_time ON validation_decisions(finding_id, decided_at);

CREATE TABLE validation_evidence (
  decision_id  TEXT NOT NULL REFERENCES validation_decisions(id) ON DELETE CASCADE, -- Keputusan
  evidence_id  TEXT NOT NULL REFERENCES finding_evidence(id) ON DELETE CASCADE, -- Bukti yang dirujuk
  PRIMARY KEY (decision_id, evidence_id)
) STRICT, WITHOUT ROWID;

-- ---------------------------------------------------------------- prioritas, remediasi, laporan
CREATE TABLE risk_scores (
  id                    TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  finding_id            TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  decision_id           TEXT NOT NULL REFERENCES validation_decisions(id), -- Keputusan terkonfirmasi yang menjadi dasar
  formula_version       TEXT NOT NULL,                     -- Mis. prio-v1
  score                 REAL NOT NULL CHECK (score >= 0 AND score <= 100), -- Skor 0-100
  components_json       TEXT NOT NULL CHECK (json_valid(components_json)), -- Nilai dan bobot tiap kriteria
  intel_snapshot_id     TEXT REFERENCES intel_snapshots(id), -- Snapshot EPSS/KEV yang dipakai
  computed_at           TEXT NOT NULL                      -- Waktu dihitung
) STRICT;
CREATE INDEX ix_risk_scores_finding ON risk_scores(finding_id, computed_at);

CREATE TABLE remediation_tasks (
  id                        TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id                TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  title                     TEXT NOT NULL,                 -- Judul pekerjaan
  guidance                  TEXT,                          -- Panduan perbaikan
  owner_name                TEXT,                          -- Pemilik (teks; tanpa akun)
  due_date                  TEXT,                          -- Tenggat
  status                    TEXT NOT NULL DEFAULT 'open' CHECK (status IN ('open','in_progress','ready_for_verification','verified','risk_accepted','reopened')), -- Status
  risk_score_id             TEXT REFERENCES risk_scores(id), -- Skor yang menentukan urutan saat dibuat
  verification_source_id    TEXT REFERENCES assessment_sources(id), -- Impor ulang yang membuktikan perbaikan
  verification_evidence_id  TEXT REFERENCES finding_evidence(id), -- Bukti verifikasi manual
  review_due_at             TEXT,                          -- Wajib untuk risk_accepted
  created_by                TEXT NOT NULL REFERENCES users(id), -- Pembuat
  created_at                TEXT NOT NULL,                 -- Waktu dibuat
  updated_at                TEXT NOT NULL,                 -- Waktu diubah
  closed_at                 TEXT,                          -- Waktu ditutup
  CHECK (status <> 'verified' OR verification_source_id IS NOT NULL OR verification_evidence_id IS NOT NULL),
  CHECK (status <> 'risk_accepted' OR review_due_at IS NOT NULL)
) STRICT;
CREATE INDEX ix_remediation_project_status ON remediation_tasks(project_id, status);

CREATE TABLE remediation_task_findings (
  task_id     TEXT NOT NULL REFERENCES remediation_tasks(id) ON DELETE CASCADE, -- Item remediasi
  finding_id  TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan terkonfirmasi
  PRIMARY KEY (task_id, finding_id)
) STRICT, WITHOUT ROWID;
CREATE INDEX ix_rtf_finding ON remediation_task_findings(finding_id);

CREATE TABLE reports (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7
  project_id       TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  assessment_id    TEXT REFERENCES assessments(id) ON DELETE SET NULL, -- Asesmen (opsional)
  template         TEXT NOT NULL CHECK (template IN ('executive','technical','developer_remediation','research_appendix')), -- Templat
  format           TEXT NOT NULL CHECK (format IN ('markdown','html','json','pdf')), -- Format ekspor
  title            TEXT NOT NULL,                          -- Judul laporan
  output_path      TEXT,                                   -- Lokasi berkas ekspor
  content_sha256   TEXT CHECK (content_sha256 IS NULL OR length(content_sha256) = 64), -- Hash isi yang diekspor
  metadata_json    TEXT NOT NULL CHECK (json_valid(metadata_json)), -- Versi alat, model, snapshot intel, jumlah per status
  status           TEXT NOT NULL CHECK (status IN ('generated','failed')), -- Hasil
  generated_by     TEXT NOT NULL REFERENCES users(id),     -- Pembuat
  generated_at     TEXT NOT NULL,                          -- Waktu dibuat (= waktu snapshot)
  CHECK (status <> 'generated' OR content_sha256 IS NOT NULL)
) STRICT;

CREATE TABLE report_items (
  report_id             TEXT NOT NULL REFERENCES reports(id) ON DELETE CASCADE, -- Laporan
  finding_id            TEXT NOT NULL REFERENCES findings(id) ON DELETE CASCADE, -- Temuan
  section               TEXT NOT NULL CHECK (section IN ('verified','status','ai_hypotheses')), -- Bagian laporan
  decision_id           TEXT REFERENCES validation_decisions(id), -- Keputusan yang dibekukan
  risk_score_id         TEXT REFERENCES risk_scores(id),   -- Skor yang dibekukan
  ai_analysis_id        TEXT REFERENCES ai_analyses(id),   -- Hipotesis yang dikutip (hanya bagian ai_hypotheses)
  PRIMARY KEY (report_id, finding_id),
  CHECK (section <> 'verified' OR decision_id IS NOT NULL),
  CHECK (ai_analysis_id IS NULL OR section = 'ai_hypotheses')
) STRICT, WITHOUT ROWID;

-- ---------------------------------------------------------------- engine, audit, pengaturan
CREATE TABLE engine_jobs (
  id               TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7 (= idempotency key IPC)
  kind             TEXT NOT NULL CHECK (kind IN ('import.parse','ai.analyze','ai.narrate','kb.index','report.render')), -- Jenis job
  status           TEXT NOT NULL CHECK (status IN ('queued','running','succeeded','failed','cancelled')), -- Status
  request_sha256   TEXT NOT NULL CHECK (length(request_sha256) = 64), -- Hash permintaan untuk deteksi duplikat
  contract_version TEXT NOT NULL,                          -- Versi kontrak IPC, mis. 1.0
  related_type     TEXT,                                   -- Jenis objek terkait
  related_id       TEXT,                                   -- ID objek terkait
  error_code       TEXT,                                   -- Kode galat
  created_at       TEXT NOT NULL,                          -- Waktu dibuat
  finished_at      TEXT                                    -- Waktu selesai
) STRICT;
CREATE INDEX ix_engine_jobs_status ON engine_jobs(status, created_at);

CREATE TABLE audit_logs (
  seq            INTEGER PRIMARY KEY AUTOINCREMENT,        -- Urutan global (rantai hash mengikuti urutan ini)
  id             TEXT NOT NULL UNIQUE CHECK (length(id) = 36), -- UUIDv7
  occurred_at    TEXT NOT NULL,                            -- Waktu kejadian
  actor_user_id  TEXT REFERENCES users(id),                -- Pelaku; NULL = sistem
  action         TEXT NOT NULL,                            -- Mis. validation.decided, evidence.secret_revealed
  object_type    TEXT NOT NULL,                            -- Jenis objek
  object_id      TEXT NOT NULL,                            -- ID objek (tanpa FK agar log bertahan setelah purge)
  project_id     TEXT,                                     -- Proyek terkait (tanpa FK)
  details_json   TEXT NOT NULL CHECK (json_valid(details_json)), -- Detail tanpa rahasia
  prev_hash      TEXT NOT NULL CHECK (length(prev_hash) = 64), -- entry_hash baris sebelumnya (64 nol untuk baris pertama)
  entry_hash     TEXT NOT NULL UNIQUE CHECK (length(entry_hash) = 64) -- SHA-256(prev_hash || kanonis(baris))
) STRICT;
CREATE INDEX ix_audit_object ON audit_logs(object_type, object_id);
CREATE INDEX ix_audit_project_time ON audit_logs(project_id, occurred_at);

CREATE TABLE application_settings (
  key             TEXT PRIMARY KEY CHECK (key GLOB '[a-z]*' AND length(key) <= 120), -- Kunci bertitik, mis. ui.theme
  value_json      TEXT NOT NULL CHECK (json_valid(value_json)), -- Nilai JSON
  value_type      TEXT NOT NULL CHECK (value_type IN ('string','number','boolean','object')), -- Tipe nilai
  is_secret_ref   INTEGER NOT NULL DEFAULT 0 CHECK (is_secret_ref IN (0, 1)), -- 1 = nilai adalah nama referensi kredensial OS
  updated_by      TEXT REFERENCES users(id),               -- Pengubah
  updated_at      TEXT NOT NULL,                           -- Waktu diubah
  CHECK (is_secret_ref = 1 OR (key NOT LIKE '%api_key%' AND key NOT LIKE '%password%' AND key NOT LIKE '%token%'))
) STRICT;

-- ---------------------------------------------------------------- view
CREATE VIEW v_finding_current_validation AS
SELECT f.id AS finding_id,
       COALESCE(d.status, 'not_validated') AS status,
       d.id AS decision_id, d.decided_at, d.decided_by
FROM findings f
LEFT JOIN validation_decisions d
  ON d.id = (SELECT d2.id FROM validation_decisions d2
             WHERE d2.finding_id = f.id
             ORDER BY d2.decided_at DESC, d2.id DESC LIMIT 1);

CREATE VIEW v_finding_latest_hypothesis AS
SELECT f.id AS finding_id, a.id AS analysis_id, a.label, a.score, a.abstained, a.model_id, a.created_at
FROM findings f
LEFT JOIN ai_analyses a
  ON a.id = (SELECT a2.id FROM ai_analyses a2
             WHERE a2.finding_id = f.id AND a2.analysis_kind = 'hypothesis' AND a2.status = 'completed'
             ORDER BY a2.created_at DESC, a2.id DESC LIMIT 1);

CREATE VIEW v_finding_provenance AS
SELECT fr.finding_id, r.id AS raw_result_id, r.json_pointer, r.rule_id, r.location_uri, r.start_line,
       s.id AS source_id, s.original_filename, s.sha256 AS source_sha256, s.tool_name, s.tool_version,
       s.assessment_id, fr.correlation_rule
FROM finding_raw_results fr
JOIN raw_results r ON r.id = fr.raw_result_id
JOIN assessment_sources s ON s.id = r.source_id
WHERE fr.unlinked_at IS NULL;

-- ---------------------------------------------------------------- pemicu append-only dan purge
CREATE TRIGGER trg_raw_results_no_update BEFORE UPDATE ON raw_results
BEGIN SELECT RAISE(ABORT, 'raw_results bersifat append-only'); END;

CREATE TRIGGER trg_sources_immutable BEFORE UPDATE OF original_filename, stored_path, sha256, size_bytes, detected_format, assessment_id ON assessment_sources
BEGIN SELECT RAISE(ABORT, 'identitas berkas impor tidak dapat diubah'); END;

CREATE TRIGGER trg_frr_only_unlink BEFORE UPDATE ON finding_raw_results
WHEN NEW.finding_id IS NOT OLD.finding_id OR NEW.raw_result_id IS NOT OLD.raw_result_id
  OR NEW.correlation_rule IS NOT OLD.correlation_rule OR NEW.linked_at IS NOT OLD.linked_at
  OR OLD.unlinked_at IS NOT NULL
BEGIN SELECT RAISE(ABORT, 'korelasi hanya dapat dipisahkan, tidak diubah'); END;

CREATE TRIGGER trg_ai_analyses_no_update BEFORE UPDATE ON ai_analyses
BEGIN SELECT RAISE(ABORT, 'ai_analyses bersifat append-only'); END;
CREATE TRIGGER trg_ai_attr_no_update BEFORE UPDATE ON ai_attributions
BEGIN SELECT RAISE(ABORT, 'ai_attributions bersifat append-only'); END;
CREATE TRIGGER trg_validation_no_update BEFORE UPDATE ON validation_decisions
BEGIN SELECT RAISE(ABORT, 'validation_decisions bersifat append-only'); END;
CREATE TRIGGER trg_risk_no_update BEFORE UPDATE ON risk_scores
BEGIN SELECT RAISE(ABORT, 'risk_scores bersifat append-only'); END;
CREATE TRIGGER trg_audit_no_update BEFORE UPDATE ON audit_logs
BEGIN SELECT RAISE(ABORT, 'audit_logs tidak dapat diubah'); END;

CREATE TRIGGER trg_risk_requires_confirmed BEFORE INSERT ON risk_scores
WHEN (SELECT status FROM validation_decisions WHERE id = NEW.decision_id) NOT IN ('confirmed','fixed_verified')
  OR (SELECT finding_id FROM validation_decisions WHERE id = NEW.decision_id) IS NOT NEW.finding_id
BEGIN SELECT RAISE(ABORT, 'skor prioritas hanya untuk temuan terkonfirmasi'); END;

CREATE TRIGGER trg_ai_attr_kind BEFORE INSERT ON ai_attributions
WHEN (SELECT analysis_kind FROM ai_analyses WHERE id = NEW.analysis_id) <> 'hypothesis'
BEGIN SELECT RAISE(ABORT, 'atribusi hanya untuk analisis hipotesis'); END;

CREATE TRIGGER trg_consent_valid BEFORE INSERT ON ai_analyses
WHEN NEW.consent_id IS NOT NULL AND NOT EXISTS (
  SELECT 1 FROM cloud_consents c JOIN findings f ON f.project_id = c.project_id
  WHERE c.id = NEW.consent_id AND f.id = NEW.finding_id AND c.model_id = NEW.model_id
    AND c.revoked_at IS NULL AND c.expires_at > NEW.created_at)
BEGIN SELECT RAISE(ABORT, 'persetujuan cloud tidak berlaku untuk proyek/model ini'); END;

CREATE TRIGGER trg_remote_model_needs_consent BEFORE INSERT ON ai_analyses
WHEN (SELECT locality FROM ai_models WHERE id = NEW.model_id) = 'remote' AND NEW.data_left_device = 0
BEGIN SELECT RAISE(ABORT, 'model jarak jauh harus ditandai data_left_device = 1'); END;

CREATE TRIGGER trg_findings_active_project BEFORE INSERT ON findings
WHEN (SELECT status FROM projects WHERE id = NEW.project_id) <> 'active'
BEGIN SELECT RAISE(ABORT, 'proyek diarsipkan bersifat baca-saja'); END;

-- Penghapusan pada tabel bukti/riwayat hanya diizinkan dalam transaksi purge.
CREATE TRIGGER trg_purge_raw_results BEFORE DELETE ON raw_results WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_sources BEFORE DELETE ON assessment_sources WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'berkas impor ditarik, bukan dihapus; penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_ai BEFORE DELETE ON ai_analyses WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_validation BEFORE DELETE ON validation_decisions WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_risk BEFORE DELETE ON risk_scores WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'penghapusan hanya lewat purge'); END;
CREATE TRIGGER trg_purge_projects BEFORE DELETE ON projects WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'hapus proyek memerlukan konfirmasi purge'); END;
CREATE TRIGGER trg_audit_no_delete BEFORE DELETE ON audit_logs WHEN (SELECT allow_purge FROM purge_guard) = 0
BEGIN SELECT RAISE(ABORT, 'audit_logs hanya dipangkas oleh kebijakan retensi'); END;
