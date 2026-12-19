# Kamus data CyberNalar

Dihasilkan dari `db/migrations/*.sql` oleh `tools/db/gen_data_dictionary.py`. Jangan disunting manual.

## schema_migrations

Riwayat migrasi yang sudah diterapkan, dengan checksum.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `version` | INTEGER | ya | PK | Nomor migrasi berurutan |
| `name` | TEXT | ya |  | Nama berkas migrasi |
| `checksum` | TEXT | ya |  | SHA-256 isi berkas migrasi |
| `applied_at` | TEXT | ya |  | Waktu migrasi diterapkan (UTC) |

## purge_guard

Sakelar satu baris yang membuka penghapusan permanen hanya di dalam transaksi purge.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `singleton` | INTEGER | ya | PK | Selalu 1; tabel satu baris |
| `allow_purge` | INTEGER | ya |  | 1 hanya di dalam transaksi purge yang dikonfirmasi pengguna |

## users

Identitas operator lokal untuk atribusi audit. Tidak ada kata sandi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `display_name` | TEXT | ya |  | Nama operator untuk atribusi audit |
| `os_account_hash` | TEXT | ya |  | SHA-256 dari SID/UID akun OS + salt workspace; bukan nama akun |
| `role` | TEXT | ya |  | Peran; MVP hanya analyst, lainnya Direncanakan |
| `is_active` | INTEGER | ya |  | 0 = dinonaktifkan; baris tidak pernah dihapus agar audit utuh |
| `created_at` | TEXT | ya |  | Waktu dibuat (UTC) |

## workspaces

Satu workspace per berkas basis data; isolasi data antarworkspace.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `singleton` | INTEGER | ya |  | Satu workspace per berkas basis data (isolasi workspace) |
| `name` | TEXT | ya |  | Nama workspace |
| `root_path` | TEXT | ya |  | Folder akar workspace (absolut, ternormalisasi) |
| `offline_mode` | INTEGER | ya |  | 1 = tidak ada akses jaringan kecuali dinyatakan |
| `retention_days` | INTEGER | tidak |  | Retensi data proyek yang diarsipkan; NULL = simpan sampai dihapus |
| `created_by` | TEXT | ya | FK → users.id | Pembuat workspace |
| `created_at` | TEXT | ya |  | Waktu dibuat (UTC) |

## projects

Penugasan berizin; induk semua data asesmen.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `workspace_id` | TEXT | ya | FK → workspaces.id | Workspace pemilik |
| `name` | TEXT | ya |  | Nama proyek (unik per workspace) |
| `asset_owner` | TEXT | ya |  | Pemilik aset yang diases |
| `purpose` | TEXT | tidak |  | Tujuan asesmen |
| `status` | TEXT | ya |  | Diarsipkan = baca-saja |
| `created_by` | TEXT | ya | FK → users.id | Pembuat |
| `created_at` | TEXT | ya |  | Waktu dibuat |
| `updated_at` | TEXT | ya |  | Waktu terakhir diubah |
| `archived_at` | TEXT | tidak |  | Waktu diarsipkan |

## authorizations

Catatan izin asesmen: pemberi izin, dokumen, masa berlaku.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek yang diizinkan |
| `grantor` | TEXT | ya |  | Pemberi izin (nama/jabatan) |
| `document_path` | TEXT | tidak |  | Lokasi salinan dokumen izin di workspace (relatif) |
| `document_sha256` | TEXT | tidak |  | Hash dokumen izin |
| `valid_from` | TEXT | ya |  | Tanggal mulai berlaku (YYYY-MM-DD) |
| `valid_until` | TEXT | ya |  | Tanggal akhir berlaku (YYYY-MM-DD) |
| `recorded_by` | TEXT | ya | FK → users.id | Pencatat |
| `recorded_at` | TEXT | ya |  | Waktu dicatat |
| `revoked_at` | TEXT | tidak |  | Diisi bila izin dicabut |

## authorization_assessment_types

Jenis asesmen yang diizinkan per otorisasi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `authorization_id` | TEXT | ya | PK, FK → authorizations.id | Otorisasi |
| `assessment_type` | TEXT | ya | PK | Jenis asesmen yang diizinkan |

## assets

Target yang diases: repo, aplikasi web, API, manifest, artefak desktop, konfigurasi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek pemilik |
| `asset_type` | TEXT | ya |  | Jenis aset |
| `name` | TEXT | ya |  | Nama yang mudah dikenali |
| `locator` | TEXT | ya |  | URL repo/path, URL dasar, path manifest, path artefak |
| `artifact_sha256` | TEXT | tidak |  | Hash artefak desktop bila ada |
| `description` | TEXT | tidak |  | Keterangan |
| `created_at` | TEXT | ya |  | Waktu dibuat |

## assessment_scopes

Aturan cakupan (termasuk/pengecualian) yang dipakai untuk menerima atau mengarantina hasil.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek |
| `authorization_id` | TEXT | ya | FK → authorizations.id | Otorisasi yang menjadi dasar aturan ini |
| `asset_id` | TEXT | tidak | FK → assets.id | Aset yang dicakup (opsional) |
| `rule_type` | TEXT | ya |  | Termasuk atau pengecualian |
| `pattern_kind` | TEXT | ya |  | Cara mencocokkan lokasi hasil |
| `pattern` | TEXT | ya |  | Pola; divalidasi di Domain sebelum disimpan |
| `note` | TEXT | tidak |  | Catatan |
| `created_at` | TEXT | ya |  | Waktu dibuat |

Indeks: `ix_assessment_scopes_project`

## assessments

Satu putaran asesmen di dalam proyek.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek |
| `name` | TEXT | ya |  | Nama asesmen (unik per proyek) |
| `domain` | TEXT | ya |  | Domain asesmen |
| `purpose` | TEXT | tidak |  | Tujuan, mis. verifikasi perbaikan |
| `is_verification` | INTEGER | ya |  | 1 = asesmen untuk verifikasi remediasi |
| `status` | TEXT | ya |  | Status siklus |
| `created_by` | TEXT | ya | FK → users.id | Pembuat |
| `created_at` | TEXT | ya |  | Waktu dibuat |
| `closed_at` | TEXT | tidak |  | Waktu diarsipkan |

## assessment_scope_links

Aturan cakupan yang berlaku untuk tiap asesmen.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `assessment_id` | TEXT | ya | PK, FK → assessments.id | Asesmen |
| `scope_id` | TEXT | ya | PK, FK → assessment_scopes.id | Aturan cakupan yang berlaku |

## assessment_sources

Berkas hasil alat yang diimpor, disimpan apa adanya dengan hash.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `assessment_id` | TEXT | ya | FK → assessments.id | Asesmen tujuan impor |
| `original_filename` | TEXT | ya |  | Nama berkas asli (hanya tampilan; tidak dipakai sebagai path) |
| `stored_path` | TEXT | ya |  | Path relatif berbasis isi: imports/<sha256[0:2]>/<sha256> |
| `sha256` | TEXT | ya |  | Hash berkas asli |
| `size_bytes` | INTEGER | ya |  | Ukuran berkas |
| `detected_format` | TEXT | ya |  | Format terdeteksi |
| `support_level` | TEXT | ya |  | Level dukungan importer |
| `tool_name` | TEXT | tidak |  | tool.driver.name dari SARIF |
| `tool_version` | TEXT | tidak |  | tool.driver.version / semanticVersion |
| `parser_version` | TEXT | ya |  | Versi importer di engine |
| `engine_version` | TEXT | ya |  | Versi engine Python |
| `processing_status` | TEXT | ya |  | Tahap pemrosesan |
| `failure_reason` | TEXT | tidak |  | Sebab gagal (mis. JSON path yang tidak valid) |
| `imported_by` | TEXT | ya | FK → users.id | Pengimpor |
| `imported_at` | TEXT | ya |  | Waktu impor |
| `withdrawn_at` | TEXT | tidak |  | Ditarik (tetap tercatat); bukan penghapusan |

Indeks: `ix_assessment_sources_sha`

## raw_results

Satu hasil mentah per entri di berkas impor; append-only.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `source_id` | TEXT | ya | FK → assessment_sources.id | Berkas impor asal |
| `json_pointer` | TEXT | ya |  | Posisi hasil di berkas asli, mis. /runs/0/results/17 (RFC 6901) |
| `rule_id` | TEXT | tidak |  | ruleId dari alat |
| `reported_level` | TEXT | tidak |  | level SARIF apa adanya (error/warning/note/none) |
| `reported_severity` | TEXT | ya |  | Severity yang dilaporkan, dipetakan oleh importer |
| `message` | TEXT | tidak |  | message.text |
| `location_uri` | TEXT | tidak |  | physicalLocation.artifactLocation.uri atau URL |
| `start_line` | INTEGER | tidak |  | region.startLine |
| `start_column` | INTEGER | tidak |  | region.startColumn |
| `end_line` | INTEGER | tidak |  | region.endLine |
| `end_column` | INTEGER | tidak |  | region.endColumn |
| `raw_json` | TEXT | ya |  | Objek hasil asli (JSON kanonis) untuk ketertelusuran |
| `raw_sha256` | TEXT | ya |  | Hash raw_json kanonis |
| `scope_decision` | TEXT | ya |  | Keputusan cakupan saat impor |
| `created_at` | TEXT | ya |  | Waktu disimpan |

Indeks: `ix_raw_results_rule`

## findings

Temuan ternormalisasi hasil korelasi satu atau lebih hasil mentah.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek |
| `first_assessment_id` | TEXT | ya | FK → assessments.id | Asesmen saat temuan pertama muncul |
| `display_key` | TEXT | ya |  | ID tampilan, mis. FND-0142 (unik per proyek) |
| `fingerprint` | TEXT | ya |  | Kunci korelasi stabil (aturan + CWE + lokasi ternormalisasi) |
| `finding_type` | TEXT | ya |  | Jenis temuan |
| `title` | TEXT | ya |  | Judul ternormalisasi |
| `description` | TEXT | tidak |  | Deskripsi |
| `primary_location` | TEXT | tidak |  | Lokasi utama (path:baris atau URL) |
| `reported_severity` | TEXT | ya |  | Severity tertinggi dari hasil mentah aktif |
| `first_seen_at` | TEXT | ya |  | Pertama terlihat |
| `last_seen_at` | TEXT | ya |  | Terakhir terlihat pada impor |

Indeks: `ix_findings_project_sev`

## finding_raw_results

Korelasi temuan ↔ hasil mentah dengan riwayat penautan dan pemisahan.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `finding_id` | TEXT | ya | PK, FK → findings.id | Temuan |
| `raw_result_id` | TEXT | ya | PK, FK → raw_results.id | Hasil mentah pembentuk |
| `correlation_rule` | TEXT | ya |  | Alasan penggabungan |
| `linked_at` | TEXT | ya | PK | Waktu ditautkan |
| `linked_by` | TEXT | tidak | FK → users.id | NULL = otomatis oleh normalizer |
| `unlinked_at` | TEXT | tidak |  | Diisi saat korelasi dipisahkan (riwayat tetap) |
| `unlinked_by` | TEXT | tidak | FK → users.id | Pemisah korelasi |

Indeks: `ux_raw_result_active_link`

## finding_evidence

Bukti pendukung temuan dari impor atau analis.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `finding_id` | TEXT | ya | FK → findings.id | Temuan |
| `evidence_type` | TEXT | ya |  | Jenis bukti |
| `origin` | TEXT | ya |  | Asal bukti |
| `raw_result_id` | TEXT | tidak | FK → raw_results.id | Hasil mentah terkait (bila dari impor) |
| `stored_path` | TEXT | tidak |  | Berkas bukti di workspace (relatif, berbasis isi) |
| `sha256` | TEXT | tidak |  | Hash berkas bukti |
| `size_bytes` | INTEGER | tidak |  | Ukuran |
| `media_type` | TEXT | tidak |  | Tipe media terdeteksi dari isi, bukan ekstensi |
| `summary` | TEXT | tidak |  | Ringkasan untuk kartu bukti |
| `is_sensitive` | INTEGER | ya |  | 1 = disamarkan secara default (mis. rahasia) |
| `integrity_status` | TEXT | ya |  | Hasil verifikasi hash terakhir |
| `integrity_checked_at` | TEXT | tidak |  | Waktu verifikasi terakhir |
| `created_by` | TEXT | tidak | FK → users.id | Pembuat (analis); NULL untuk impor |
| `created_at` | TEXT | ya |  | Waktu dibuat |

Indeks: `ix_finding_evidence_finding`

## intel_snapshots

Versi data eksternal (KEV, EPSS, CWE, OSV) yang dipakai.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `source` | TEXT | ya |  | Sumber data |
| `version` | TEXT | ya |  | Versi/tanggal rilis sumber |
| `retrieved_at` | TEXT | ya |  | Waktu diunduh/diimpor |
| `sha256` | TEXT | ya |  | Hash berkas snapshot |
| `license` | TEXT | ya |  | Lisensi data sumber |
| `record_count` | INTEGER | ya |  | Jumlah rekaman |

## cwe_entries

Katalog CWE luring.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `cwe_id` | INTEGER | ya | PK | Nomor CWE |
| `name` | TEXT | ya |  | Nama resmi |
| `abstraction` | TEXT | tidak |  | Pillar/Class/Base/Variant |
| `intel_snapshot_id` | TEXT | ya | FK → intel_snapshots.id | Snapshot katalog CWE asal |

## vulnerability_references

Pengenal kerentanan eksternal (CVE, GHSA, OSV).

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `scheme` | TEXT | ya |  | Skema pengenal |
| `external_id` | TEXT | ya |  | Mis. CVE-2026-33634 |
| `title` | TEXT | tidak |  | Judul singkat |

## vulnerability_intel

Nilai KEV dan EPSS per referensi per snapshot.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `vuln_ref_id` | TEXT | ya | PK, FK → vulnerability_references.id | Referensi kerentanan |
| `intel_snapshot_id` | TEXT | ya | PK, FK → intel_snapshots.id | Snapshot asal nilai |
| `kev_listed` | INTEGER | tidak |  | Tercantum di CISA KEV pada snapshot ini |
| `kev_date_added` | TEXT | tidak |  | Tanggal masuk KEV |
| `epss_score` | REAL | tidak |  | Probabilitas EPSS |
| `epss_percentile` | REAL | tidak |  | Persentil EPSS |

## cwe_mappings

Pemetaan temuan ↔ CWE beserta sumbernya.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `finding_id` | TEXT | ya | PK, FK → findings.id | Temuan |
| `cwe_id` | INTEGER | ya | PK, FK → cwe_entries.cwe_id | CWE |
| `source` | TEXT | ya | PK | Siapa yang memetakan |
| `is_primary` | INTEGER | ya |  | CWE utama untuk tampilan dan fingerprint |
| `mapped_at` | TEXT | ya |  | Waktu dipetakan |

Indeks: `ix_cwe_mappings_cwe`

## cve_mappings

Pemetaan temuan ↔ CVE/GHSA/OSV.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `finding_id` | TEXT | ya | PK, FK → findings.id | Temuan (umumnya dependensi) |
| `vuln_ref_id` | TEXT | ya | PK, FK → vulnerability_references.id | Referensi CVE/GHSA/OSV |
| `source` | TEXT | ya |  | Siapa yang memetakan |
| `mapped_at` | TEXT | ya |  | Waktu dipetakan |

Indeks: `ix_cve_mappings_vuln`

## ai_models

Model yang terdaftar beserta lokasi eksekusi (lokal/jarak jauh).

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `name` | TEXT | ya |  | Nama model, mis. xai-vd atau llama3.2 |
| `version` | TEXT | ya |  | Versi/tag |
| `kind` | TEXT | ya |  | Peran model |
| `provider` | TEXT | ya |  | Penyedia |
| `locality` | TEXT | ya |  | remote = data dapat keluar perangkat |
| `endpoint_host` | TEXT | tidak |  | Host endpoint (tanpa kredensial) |
| `credential_ref` | TEXT | tidak |  | Nama entri di penyimpan kredensial OS; BUKAN kunci API |
| `artifact_sha256` | TEXT | tidak |  | Hash berkas model lokal |
| `enabled` | INTEGER | ya |  | Model aktif |
| `registered_at` | TEXT | ya |  | Waktu didaftarkan |

## cloud_consents

Persetujuan eksplisit per proyek untuk mengirim data ke penyedia jarak jauh.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek yang mengizinkan |
| `model_id` | TEXT | ya | FK → ai_models.id | Model jarak jauh yang diizinkan |
| `purpose` | TEXT | ya |  | Tujuan pemakaian |
| `data_categories` | TEXT | ya |  | Larik JSON kategori data yang boleh dikirim |
| `redaction_profile` | TEXT | ya |  | Profil redaksi sebelum dikirim |
| `granted_by` | TEXT | ya | FK → users.id | Pemberi persetujuan |
| `granted_at` | TEXT | ya |  | Waktu persetujuan |
| `expires_at` | TEXT | ya |  | Kedaluwarsa (wajib) |
| `revoked_at` | TEXT | tidak |  | Dicabut |

## ai_analyses

Hipotesis, narasi, dan baseline AI; append-only.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `finding_id` | TEXT | ya | FK → findings.id | Temuan yang dianalisis |
| `model_id` | TEXT | ya | FK → ai_models.id | Model yang dipakai |
| `analysis_kind` | TEXT | ya |  | Jenis analisis |
| `status` | TEXT | ya |  | Hasil eksekusi |
| `label` | TEXT | tidak |  | Label hipotesis |
| `score` | REAL | tidak |  | Skor terkalibrasi |
| `calibrated` | INTEGER | ya |  | 1 = skor terkalibrasi |
| `abstained` | INTEGER | ya |  | 1 = model menolak memutuskan |
| `explanation_method` | TEXT | ya |  | Metode atribusi |
| `narration_text` | TEXT | tidak |  | Narasi LLM (bukan bukti) |
| `input_fingerprint` | TEXT | ya |  | Hash fitur/masukan untuk reproduksi |
| `seed` | INTEGER | tidak |  | Seed acak |
| `engine_version` | TEXT | ya |  | Versi engine |
| `data_left_device` | INTEGER | ya |  | 1 bila dikirim ke penyedia jarak jauh |
| `consent_id` | TEXT | tidak | FK → cloud_consents.id | Persetujuan yang dipakai |
| `error_code` | TEXT | tidak |  | Kode galat bila gagal |
| `created_at` | TEXT | ya |  | Waktu dibuat |

Indeks: `ix_ai_analyses_finding`

## ai_attributions

Atribusi SHAP/LIME per hipotesis.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `analysis_id` | TEXT | ya | PK, FK → ai_analyses.id | Analisis |
| `method` | TEXT | ya | PK | Metode |
| `rank` | INTEGER | ya | PK | Urutan kontribusi (1 = terbesar) |
| `feature` | TEXT | ya |  | Nama fitur atau token |
| `weight` | REAL | ya |  | Nilai kontribusi bertanda |
| `token_span` | TEXT | tidak |  | Rentang token LIME "awal:akhir" bila ada |

## validation_decisions

Keputusan validasi manusia; append-only, status terkini = keputusan terakhir.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `finding_id` | TEXT | ya | FK → findings.id | Temuan |
| `status` | TEXT | ya |  | Keputusan |
| `reason` | TEXT | ya |  | Alasan wajib |
| `decided_by` | TEXT | ya | FK → users.id | Pengambil keputusan (selalu manusia) |
| `decided_at` | TEXT | ya |  | Waktu keputusan |
| `ai_analysis_seen_id` | TEXT | tidak | FK → ai_analyses.id | Hipotesis yang terlihat saat memutuskan (untuk studi bias otomasi) |
| `bulk_batch_id` | TEXT | tidak |  | ID batch bila validasi massal |
| `supersedes_id` | TEXT | tidak | FK → validation_decisions.id | Keputusan sebelumnya yang digantikan |
| `review_due_at` | TEXT | tidak |  | Wajib untuk risk_accepted |

Indeks: `ix_validation_finding_time`

## validation_evidence

Bukti yang dirujuk oleh keputusan validasi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `decision_id` | TEXT | ya | PK, FK → validation_decisions.id | Keputusan |
| `evidence_id` | TEXT | ya | PK, FK → finding_evidence.id | Bukti yang dirujuk |

## risk_scores

Riwayat skor prioritas untuk temuan terkonfirmasi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `finding_id` | TEXT | ya | FK → findings.id | Temuan |
| `decision_id` | TEXT | ya | FK → validation_decisions.id | Keputusan terkonfirmasi yang menjadi dasar |
| `formula_version` | TEXT | ya |  | Mis. prio-v1 |
| `score` | REAL | ya |  | Skor 0-100 |
| `components_json` | TEXT | ya |  | Nilai dan bobot tiap kriteria |
| `intel_snapshot_id` | TEXT | tidak | FK → intel_snapshots.id | Snapshot EPSS/KEV yang dipakai |
| `computed_at` | TEXT | ya |  | Waktu dihitung |

Indeks: `ix_risk_scores_finding`

## remediation_tasks

Pekerjaan perbaikan dan buktinya.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek |
| `title` | TEXT | ya |  | Judul pekerjaan |
| `guidance` | TEXT | tidak |  | Panduan perbaikan |
| `owner_name` | TEXT | tidak |  | Pemilik (teks; tanpa akun) |
| `due_date` | TEXT | tidak |  | Tenggat |
| `status` | TEXT | ya |  | Status |
| `risk_score_id` | TEXT | tidak | FK → risk_scores.id | Skor yang menentukan urutan saat dibuat |
| `verification_source_id` | TEXT | tidak | FK → assessment_sources.id | Impor ulang yang membuktikan perbaikan |
| `verification_evidence_id` | TEXT | tidak | FK → finding_evidence.id | Bukti verifikasi manual |
| `review_due_at` | TEXT | tidak |  | Wajib untuk risk_accepted |
| `created_by` | TEXT | ya | FK → users.id | Pembuat |
| `created_at` | TEXT | ya |  | Waktu dibuat |
| `updated_at` | TEXT | ya |  | Waktu diubah |
| `closed_at` | TEXT | tidak |  | Waktu ditutup |

Indeks: `ix_remediation_project_status`

## remediation_task_findings

Temuan yang dicakup item remediasi.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `task_id` | TEXT | ya | PK, FK → remediation_tasks.id | Item remediasi |
| `finding_id` | TEXT | ya | PK, FK → findings.id | Temuan terkonfirmasi |

Indeks: `ix_rtf_finding`

## reports

Laporan yang diekspor beserta hash isinya.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 |
| `project_id` | TEXT | ya | FK → projects.id | Proyek |
| `assessment_id` | TEXT | tidak | FK → assessments.id | Asesmen (opsional) |
| `template` | TEXT | ya |  | Templat |
| `format` | TEXT | ya |  | Format ekspor |
| `title` | TEXT | ya |  | Judul laporan |
| `output_path` | TEXT | tidak |  | Lokasi berkas ekspor |
| `content_sha256` | TEXT | tidak |  | Hash isi yang diekspor |
| `metadata_json` | TEXT | ya |  | Versi alat, model, snapshot intel, jumlah per status |
| `status` | TEXT | ya |  | Hasil |
| `generated_by` | TEXT | ya | FK → users.id | Pembuat |
| `generated_at` | TEXT | ya |  | Waktu dibuat (= waktu snapshot) |

## report_items

Temuan beku di dalam laporan beserta keputusan dan skor yang dikutip.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `report_id` | TEXT | ya | PK, FK → reports.id | Laporan |
| `finding_id` | TEXT | ya | PK, FK → findings.id | Temuan |
| `section` | TEXT | ya |  | Bagian laporan |
| `decision_id` | TEXT | tidak | FK → validation_decisions.id | Keputusan yang dibekukan |
| `risk_score_id` | TEXT | tidak | FK → risk_scores.id | Skor yang dibekukan |
| `ai_analysis_id` | TEXT | tidak | FK → ai_analyses.id | Hipotesis yang dikutip (hanya bagian ai_hypotheses) |

## engine_jobs

Job IPC ke engine Python (idempotensi dan pemulihan).

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `id` | TEXT | ya | PK | UUIDv7 (= idempotency key IPC) |
| `kind` | TEXT | ya |  | Jenis job |
| `status` | TEXT | ya |  | Status |
| `request_sha256` | TEXT | ya |  | Hash permintaan untuk deteksi duplikat |
| `contract_version` | TEXT | ya |  | Versi kontrak IPC, mis. 1.0 |
| `related_type` | TEXT | tidak |  | Jenis objek terkait |
| `related_id` | TEXT | tidak |  | ID objek terkait |
| `error_code` | TEXT | tidak |  | Kode galat |
| `created_at` | TEXT | ya |  | Waktu dibuat |
| `finished_at` | TEXT | tidak |  | Waktu selesai |

Indeks: `ix_engine_jobs_status`

## audit_logs

Log audit berantai hash; tidak dapat diubah.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `seq` | INTEGER | ya | PK | Urutan global (rantai hash mengikuti urutan ini) |
| `id` | TEXT | ya |  | UUIDv7 |
| `occurred_at` | TEXT | ya |  | Waktu kejadian |
| `actor_user_id` | TEXT | tidak | FK → users.id | Pelaku; NULL = sistem |
| `action` | TEXT | ya |  | Mis. validation.decided, evidence.secret_revealed |
| `object_type` | TEXT | ya |  | Jenis objek |
| `object_id` | TEXT | ya |  | ID objek (tanpa FK agar log bertahan setelah purge) |
| `project_id` | TEXT | tidak |  | Proyek terkait (tanpa FK) |
| `details_json` | TEXT | ya |  | Detail tanpa rahasia |
| `prev_hash` | TEXT | ya |  | entry_hash baris sebelumnya (64 nol untuk baris pertama) |
| `entry_hash` | TEXT | ya |  | SHA-256(prev_hash || kanonis(baris)) |

Indeks: `ix_audit_project_time`, `ix_audit_object`

## application_settings

Pengaturan aplikasi; rahasia hanya sebagai referensi kredensial OS.

| Kolom | Tipe | Wajib | Kunci | Deskripsi |
| --- | --- | --- | --- | --- |
| `key` | TEXT | ya | PK | Kunci bertitik, mis. ui.theme |
| `value_json` | TEXT | ya |  | Nilai JSON |
| `value_type` | TEXT | ya |  | Tipe nilai |
| `is_secret_ref` | INTEGER | ya |  | 1 = nilai adalah nama referensi kredensial OS |
| `updated_by` | TEXT | tidak | FK → users.id | Pengubah |
| `updated_at` | TEXT | ya |  | Waktu diubah |

## View

- `v_finding_current_validation`
- `v_finding_latest_hypothesis`
- `v_finding_provenance`

## Pemicu

- `trg_ai_analyses_no_update`
- `trg_ai_attr_kind`
- `trg_ai_attr_no_update`
- `trg_audit_no_delete`
- `trg_audit_no_update`
- `trg_consent_valid`
- `trg_findings_active_project`
- `trg_frr_only_unlink`
- `trg_purge_ai`
- `trg_purge_projects`
- `trg_purge_raw_results`
- `trg_purge_risk`
- `trg_purge_sources`
- `trg_purge_validation`
- `trg_raw_results_no_update`
- `trg_remote_model_needs_consent`
- `trg_risk_no_update`
- `trg_risk_requires_confirmed`
- `trg_sources_immutable`
- `trg_validation_no_update`
