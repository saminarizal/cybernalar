# 05 — Database Documentation

> Versi skema: migrasi `0005_import_formats_0_2` · Kamus data lengkap (dibangkitkan dari migrasi): [architecture/data-dictionary.md](../architecture/data-dictionary.md) · ERD: [architecture/erd.mmd](../architecture/erd.mmd)

## 1. Ringkasan
| Butir | Nilai |
|---|---|
| Mesin | SQLite (paket `SQLitePCLRaw.bundle_e_sqlite3` 2.1.14), mode WAL, `foreign_keys=ON` |
| Penulis | Hanya proses .NET (ADR-0012); engine tidak membuka basis data workspace |
| Objek skema akhir | 47 tabel, 3 view, 38 pemicu |
| Akses data | SQL eksplisit tanpa ORM, di `CyberNalar.Infrastructure/Persistence/Repositories` |
| Migrasi | `db/migrations/0001`–`0005`, tertanam di aplikasi, diverifikasi checksum setiap kali workspace dibuka, dengan cadangan sebelum migrasi |
| Enkripsi saat disimpan | Tidak ada (AUD-07); cadangan dapat dienkripsi AES-256-GCM |

## 2. Migrasi
| Migrasi | Isi |
|---|---|
| `0001_initial_schema` | Inti: workspace, pengguna, proyek, otorisasi, aset, cakupan, asesmen, sumber impor, hasil mentah, temuan, bukti, intel (CWE, CVE), model AI, persetujuan awan, analisis AI awal, validasi, skor risiko, remediasi awal, laporan awal, job engine, log audit, pengaturan |
| `0002_security_assessment_engine` | Sumber impor diperluas (format, hash, alat), tautan hasil mentah ke temuan, pemetaan CWE, keputusan validasi dengan status baru |
| `0003_ai_intelligence` | Analisis AI append-only berversi, rujukan analisis, tinjauan analis, peringkat prioritas, `assets.criticality` (1–5) |
| `0004_reporting_remediation` | Remediasi enam status dengan riwayat, catatan, verifikasi dan buktinya; laporan berversi, item versi, dan riwayat ekspor |
| `0005_import_formats_0_2` | `assessment_sources.detected_format` menerima 22 format 0.2.0 |

Tabel bersufiks `_new` di migrasi adalah pola rebuild SQLite (buat baru, salin, hapus lama, ganti nama). Nama akhirnya tanpa sufiks.

## 3. Kelompok tabel
| Kelompok | Tabel utama |
|---|---|
| Workspace dan pengaturan | `workspaces`, `users`, `application_settings`, `schema_migrations`, `purge_guard` |
| Proyek dan otorisasi | `projects`, `authorizations`, `authorization_assessment_types` |
| Aset, cakupan, asesmen | `assets`, `assessment_scopes`, `assessments`, `assessment_scope_links` |
| Impor dan temuan | `assessment_sources`, `raw_results`, `findings`, `finding_raw_results`, `finding_evidence` |
| Intel | `intel_snapshots`, `cwe_entries`, `vulnerability_references`, `vulnerability_intel`, `cwe_mappings`, `cve_mappings` |
| Validasi | `validation_decisions`, `validation_evidence` |
| AI | `ai_models`, `cloud_consents`, `ai_analyses`, `ai_analysis_references`, `ai_analysis_reviews`, `ai_review_items` |
| Prioritas | `priority_rankings`, `priority_ranking_items` |
| Remediasi | `remediation_tasks`, `remediation_task_findings`, `remediation_status_history`, `remediation_notes`, `remediation_verifications`, `remediation_verification_evidence` |
| Laporan | `reports`, `report_versions`, `report_version_items`, `report_exports`, `report_items` |
| Operasional | `engine_jobs`, `audit_logs` |

View: `v_finding_current_validation` (keputusan terakhir), `v_finding_latest_hypothesis` (analisis terakhir), `v_finding_provenance` (asal temuan).

Tabel yang dibuat di 0001 tetapi tidak ditulis aplikasi 0.2.0:

- `risk_scores`: skor kini disimpan di `priority_ranking_items`.
- `ai_attributions`: disiapkan untuk atribusi SHAP/LIME yang belum dibangun.

## 4. Aturan integritas di tingkat basis data
Pemicu SQLite menegakkan aturan yang juga dicek di layanan .NET, sebagai lapis kedua:

- tabel append-only (hasil mentah, keputusan validasi, analisis AI, versi laporan, log audit) menolak UPDATE dan DELETE;
- remediasi tidak dapat berstatus `resolved` tanpa verifikasi;
- model jarak jauh tidak dapat dipakai tanpa persetujuan awan (`trg_remote_model_needs_consent`);
- penghapusan data dijaga `purge_guard`.

Pemeriksaan skema: `tools/db/test_schema.py` memeriksa integrity check, foreign key, dan pemindahan data antar-migrasi.

## 5. Log audit
`audit_logs` berantai hash: setiap baris menyimpan hash baris sebelumnya. Rantainya dapat diverifikasi dari aplikasi. Peristiwa yang dicatat antara lain pembuatan dan perubahan proyek, otorisasi, aset, impor, keputusan validasi, analisis dan tinjauan AI, persetujuan awan, peringkat prioritas, remediasi, laporan, dan ekspor.

## 6. Lokasi berkas
`<workspace>/workspace.db` beserta berkas WAL, salinan berkas impor dan bukti yang dialamatkan oleh hash, folder `backups/`, ekspor laporan, dan indeks basis pengetahuan. Lokasi bawaan: [12](12-instalasi.md) §3.

## 7. Pemeliharaan skema
Lihat [14](14-pemeliharaan.md) §3. Kamus data dan ERD harus dibangkitkan ulang dengan `python3 tools/db/gen_data_dictionary.py` setiap kali migrasi ditambahkan. Pemeriksaan otomatisnya di CI belum ada (AUD-08).
