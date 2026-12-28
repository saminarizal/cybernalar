-- cybernalar:foreign_keys=off
-- 0008 — Izin dan catatan uji ketahanan (ADR-0026, kontrak IPC 1.4).
--
-- (1) Izin uji ketahanan per proyek, mati secara bawaan (penambahan kolom aditif).
-- (2) scan_runs.tool_id menerima 'resilience'. SQLite tidak dapat mengubah CHECK, jadi tabel
--     dibangun ulang (seperti 0005). Kolom, indeks, dan FK disalin apa adanya; data tidak diubah.

ALTER TABLE project_scan_settings
  ADD COLUMN allow_resilience INTEGER NOT NULL DEFAULT 0 CHECK (allow_resilience IN (0, 1)); -- 1 = boleh menjalankan uji ketahanan terhadap host target yang diotorisasi

CREATE TABLE scan_runs_new (
  id                  TEXT PRIMARY KEY CHECK (length(id) = 36), -- UUIDv7; sama dengan job_id engine
  project_id          TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE, -- Proyek
  assessment_id       TEXT NOT NULL REFERENCES assessments(id) ON DELETE CASCADE, -- Asesmen
  asset_id            TEXT REFERENCES assets(id) ON DELETE SET NULL, -- Aset target
  tool_id             TEXT NOT NULL CHECK (tool_id IN ('opengrep','gitleaks','trivy','osv-scanner','zap','nuclei','resilience')), -- Alat atau uji ketahanan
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
INSERT INTO scan_runs_new (id, project_id, assessment_id, asset_id, tool_id, tool_version, tool_sha256, target, network_hosts_json, status, exit_code, duration_s, source_id, failure_reason, started_by, started_at, finished_at)
SELECT id, project_id, assessment_id, asset_id, tool_id, tool_version, tool_sha256, target, network_hosts_json, status, exit_code, duration_s, source_id, failure_reason, started_by, started_at, finished_at
FROM scan_runs;
DROP TABLE scan_runs;
ALTER TABLE scan_runs_new RENAME TO scan_runs;
CREATE INDEX ix_scan_runs_assessment ON scan_runs(assessment_id, started_at);
