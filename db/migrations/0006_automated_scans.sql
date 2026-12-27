-- 0006 — Pemindaian otomatis dengan alat resmi (ADR-0025, kontrak IPC 1.4).
--
-- Perubahan aditif: izin jaringan per proyek dan catatan setiap proses alat. Data lama tidak diubah.

CREATE TABLE project_scan_settings (
  project_id          TEXT PRIMARY KEY REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  allow_target_network INTEGER NOT NULL DEFAULT 0 CHECK (allow_target_network IN (0, 1)), -- 1 = boleh menghubungi target web dalam cakupan yang diotorisasi
  allow_tool_data     INTEGER NOT NULL DEFAULT 0 CHECK (allow_tool_data IN (0, 1)), -- 1 = boleh mengunduh alat dan data alat (rilis GitHub, basis data Trivy)
  allow_osv_api       INTEGER NOT NULL DEFAULT 0 CHECK (allow_osv_api IN (0, 1)), -- 1 = boleh mengirim nama dan versi paket ke api.osv.dev
  updated_by          TEXT NOT NULL REFERENCES users(id),   -- Pengubah terakhir
  updated_at          TEXT NOT NULL                         -- Waktu perubahan terakhir
) STRICT;

CREATE TABLE scan_runs (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7; sama dengan job_id engine
  project_id          TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  assessment_id       TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen
  asset_id            TEXT REFERENCES assets(id) ON DELETE SET NULL, -- Aset target
  tool_id             TEXT NOT NULL CHECK (tool_id IN ('opengrep','gitleaks','trivy','osv-scanner','zap','nuclei')), -- Alat
  tool_version        TEXT,                                 -- Versi dari manifest yang dipatok
  tool_sha256         TEXT CHECK (tool_sha256 IS NULL OR length(tool_sha256) = 64), -- SHA-256 rilis alat yang diverifikasi
  target              TEXT NOT NULL,                        -- Folder atau URL yang dipindai
  network_hosts_json  TEXT NOT NULL DEFAULT '[]' CHECK (json_valid(network_hosts_json)), -- Host yang boleh dihubungi proses ini
  status              TEXT NOT NULL CHECK (status IN ('running','succeeded','failed','cancelled')), -- Status
  exit_code           INTEGER,                              -- Kode keluar alat
  duration_s          REAL CHECK (duration_s IS NULL OR duration_s >= 0), -- Lama proses
  source_id           TEXT REFERENCES assessment_sources(id) ON DELETE SET NULL, -- Hasil impor dari keluaran alat
  failure_reason      TEXT,                                 -- Kode problem + penjelasan aman
  started_by          TEXT NOT NULL REFERENCES users(id),   -- Pengguna yang memulai
  started_at          TEXT NOT NULL,                        -- Mulai
  finished_at         TEXT                                  -- Selesai/gagal/batal
) STRICT;
CREATE INDEX ix_scan_runs_assessment ON scan_runs(assessment_id, started_at);
