# Kasus Uji

> 2026-12-23. Setiap kasus menunjuk uji otomatis yang menjalankannya (nama metode/fungsi). Hasil eksekusi ada di [test-execution-report](test-execution-report.md); kasus tanpa uji otomatis ditandai "manual".
> Singkatan lokasi: **N** = `tests/CyberNalar.Tests`, **D** = `tests/CyberNalar.Desktop.Tests`, **E** = `engines/security/tests`, **S** = `tools/db/test_schema.py`.

## Proyek, otorisasi, cakupan (PRJ)
| ID | Kasus | Langkah / masukan | Hasil yang diharapkan | Uji |
|---|---|---|---|---|
| TC-PRJ-01 | Proyek wajib pernyataan otorisasi | Buat proyek tanpa pernyataan | Ditolak, tidak ada data tersimpan | N `Project_requires_authorization_statement`, `Invalid_first_asset_leaves_no_partial_project` |
| TC-PRJ-02 | Otorisasi dicabut memblokir cakupan dan asesmen baru | Cabut otorisasi lalu tambah aturan | Ditolak | N `Revoked_authorization_blocks_new_scope_and_assessments` |
| TC-PRJ-03 | Pola cakupan sesuai jenis aset | URL prefix pada repositori | Ditolak | N `Scope_pattern_must_fit_asset_type` |

## Impor (IMP)
| ID | Kasus | Hasil yang diharapkan | Uji |
|---|---|---|---|
| TC-IMP-01 | Dua alat SAST dideduplikasi | Temuan gabungan dengan provenance kedua alat | N `Two_sast_tools_are_deduplicated_into_shared_findings` |
| TC-IMP-02 | SCA lintas alat digabung per paket+ID kerentanan | 75 temuan, 3 hasil mentah per CVE | N `Two_sca_tools_merge_by_package_and_vulnerability_id` |
| TC-IMP-03 | Hasil di luar cakupan dikarantina/dikecualikan | Tidak menjadi temuan | N `Results_outside_authorized_scope_are_quarantined_or_excluded` |
| TC-IMP-04 | Impor wajib aturan cakupan dan otorisasi aktif | Ditolak | N `Import_requires_scope_rules_and_active_authorization` |
| TC-IMP-05 | Laporan sama tidak diimpor dua kali | Ditolak | N `The_same_report_cannot_be_imported_twice_into_one_assessment` |
| TC-IMP-06 | Format tidak didukung tercatat gagal dan dapat diulang | Status failed, dapat diulang | N `Unsupported_report_is_recorded_as_failed_and_can_be_retried` |
| TC-IMP-07 | JSON berbahaya (kedalaman, NaN, kunci ganda, bukan UTF-8, BOM) | Ditolak dengan kode tipe | E `test_depth_limit`, `test_pathological_nesting_does_not_crash`, `test_non_standard_constants_rejected`, `test_duplicate_keys_rejected`, `test_not_json_and_not_utf8`, `test_bom_is_accepted` |
| TC-IMP-08 | Batas ukuran dan jumlah hasil | `too_large` | E `test_size_limit`, `test_result_count_limit` |
| TC-IMP-09 | Pembatalan kooperatif | `cancelled`, tercatat di riwayat | E `test_cancellation_is_cooperative`; N `Cancellation_is_tracked_in_assessment_history` |

## Validasi (VAL), AI (AI), prioritas (PRI)
| ID | Kasus | Hasil yang diharapkan | Uji |
|---|---|---|---|
| TC-VAL-01 | Keputusan butuh alasan; Terkonfirmasi butuh bukti | Ditolak tanpa itu | N `Validation_requires_justification_evidence_and_keeps_scanner_results_distinct` |
| TC-VAL-02 | Perbaikan terverifikasi hanya dari Terkonfirmasi | Transisi lain ditolak | N `Fixed_verified_needs_prior_confirmation_and_same_decision_is_not_repeated` |
| TC-VAL-03 | Hipotesis AI tidak mengubah status manusia | Status tetap | N `Ai_hypothesis_never_changes_human_status` |
| TC-AI-01 | Analisis berversi dengan rujukan, tidak mengubah validasi | Versi 1, rujukan sumber@versi | N `Finding_analysis_is_versioned_with_references_and_never_changes_validation` |
| TC-AI-02 | Hipotesis tanpa dasar disimpan tanpa label | Label null | N `Ungrounded_hypothesis_is_stored_without_label` |
| TC-AI-03 | Tinjauan AI diaudit, penolakan wajib catatan | Ditolak tanpa catatan | N `Review_is_audited_needs_notes_for_rejection_and_keeps_validation` |
| TC-AI-04 | Kutipan bukti dan rujukan diperiksa pasca-model | Butir tanpa dasar ditandai | E `test_finding_analysis_is_grounded_and_traceable` |
| TC-AI-05 | Keluaran tidak valid diperbaiki sekali lalu gagal tercatat | `model_output_invalid` | E `test_invalid_output_is_repaired_once_then_recorded_as_failed`, `test_valid_json_that_breaks_the_schema_twice_is_recorded_not_raised` |
| TC-AI-06 | Penyedia jarak jauh butuh persetujuan; kredensial hanya header | Ditolak tanpa persetujuan | N `Remote_provider_needs_online_workspace_consent_and_gets_credential_only_as_header`; E `test_remote_provider_requires_valid_consent_and_strict_profile_drops_code` |
| TC-AI-07 | Data tidak tepercaya dipagari (prompt injection) | Pagar tidak dapat ditutup | E `test_untrusted_data_is_fenced_and_cannot_close_the_fence` |
| TC-PRI-01 | TOPSIS sama dengan implementasi independen | Skor sama | E `test_topsis_matches_independent_implementation` |
| TC-PRI-02 | Kriteria tidak tumpang tindih; severity terpisah | — | E `test_criteria_avoid_double_counting`, `test_prioritize_topsis_explains_and_keeps_severity_separate` |
| TC-PRI-03 | Rank reversal dan Kendall | Sesuai hitungan tangan | E `test_rank_reversal_and_kendall` |
| TC-PRI-04 | Antrean tinjauan mengikuti peringkat terakhir | Urutan sesuai | N `Queue_orders_by_latest_priority_ranking` |

## Remediasi (REM), laporan (RPT), ikhtisar (DASH)
| ID | Kasus | Hasil yang diharapkan | Uji |
|---|---|---|---|
| TC-REM-01 | Terselesaikan butuh temuan tervalidasi, bukti per temuan, persetujuan | Penolakan di setiap langkah yang kurang | N `Remediation_requires_validated_findings_evidence_and_human_approval_to_resolve` |
| TC-REM-02 | Risiko diterima butuh pemilik dan tanggal ke depan | Ditolak tanpa itu | N `Accepted_risk_needs_owner_and_future_review_and_marks_findings` |
| TC-REM-03 | Aturan transisi dan panjang alasan | Teori domain | N `RemediationAndReportDomainTests` |
| TC-RPT-01 | Laporan memisah tervalidasi/belum diverifikasi/AI, 17 bagian, menyamarkan rahasia | Sesuai | N `Report_separates_validated_unverified_and_ai_redacts_and_exports_all_formats` |
| TC-RPT-02 | PDF/DOCX/JSON/CSV dibaca ulang pembaca independen | PdfPig, OpenXml, JSON, CSV valid | sama dengan TC-RPT-01 |
| TC-RPT-03 | Versi lama tidak berubah | Hash tetap | sama |
| TC-RPT-04 | Pratinjau, simpan versi, ekspor dari UI | Riwayat ekspor bertambah | D `Main_screens_render_at_viewport` |
| TC-DASH-01 | Metrik ikhtisar dari data tersimpan | Cocok dengan data yang disisipkan | N `Dashboard_metrics_come_from_persisted_data` |

## Basis data (DB)
| ID | Kasus | Uji |
|---|---|---|
| TC-DB-01 | Migrasi 0001–0004, data lama dipindahkan, integritas dan FK bersih | S (69 pemeriksaan) ; N `New_workspace_is_migrated_and_intact` |
| TC-DB-02 | Trigger remediasi menolak resolved tanpa verifikasi bersetuju | S `check_0004` |
| TC-DB-03 | Rantai audit utuh; baris audit tidak dapat diubah; perubahan di luar aplikasi terdeteksi | N `Every_change_is_audited_in_an_intact_chain`, `Audit_rows_cannot_be_updated`, `Audit_tampering_outside_the_app_is_detected` |
| TC-DB-04 | Riwayat migrasi yang diubah ditolak | N `Pending_migration_check_rejects_tampered_history` |
| TC-DB-05 | Cadangan polos/terenkripsi dipulihkan; cadangan workspace lain ditolak | N `Plain_backup_restores_previous_state`, `Encrypted_backup_needs_the_right_passphrase`, `Backup_from_another_workspace_is_rejected` |

## Skenario gagal (FAIL)
| ID | Skenario | Hasil yang diharapkan | Uji |
|---|---|---|---|
| TC-FAIL-01 | Berkas bukti dihapus di luar aplikasi | Integritas "Gagal", bukan crash | N `Missing_evidence_file_is_reported_as_failed_integrity_not_a_crash` |
| TC-FAIL-02 | Bukti diubah setelah dipakai keputusan | Laporan menandai "Gagal" | N `Corrupted_evidence_is_labelled_in_the_report` |
| TC-FAIL-03 | Bukti berintegritas gagal dipakai untuk konfirmasi | Ditolak | N `Evidence_with_failed_integrity_cannot_back_a_confirmation` |
| TC-FAIL-04 | Folder ekspor terblokir | Ekspor gagal, tidak ada catatan ekspor/audit; berhasil setelah dibuka | N `Failed_export_records_nothing_and_succeeds_on_retry` |
| TC-FAIL-05 | Model AI tidak berjalan (port tertutup) | `model_unavailable` | E `test_model_not_running_is_reported_as_unavailable` |
| TC-FAIL-06 | Koneksi putus di tengah respons / direset | `model_unavailable` | E `test_connection_dropped_mid_response_is_unavailable`, `test_connection_reset_without_response_is_unavailable` |
| TC-FAIL-07 | Model lambat | `timeout` < 3 s untuk batas 1 s | E `test_slow_model_hits_timeout` |
| TC-FAIL-08 | Respons bukan JSON, HTTP 500/404, bentuk salah, terlalu besar | Kode masalah bertipe | E `test_broken_chat_responses_are_typed_problems[*]`, `test_oversized_response_is_rejected` |
| TC-FAIL-09 | Job analisis: model mati / jaringan hilang setelah temuan pertama | Job gagal dengan kode; kesalahan sementara dapat diulang | E `test_analysis_job_with_model_down_fails_with_problem_and_no_result`, `test_network_lost_after_first_finding_fails_the_job`, `test_job_error_marks_transient_model_failures_as_retriable` |
| TC-FAIL-10 | Laporan terpotong 10/50/97% | Ditolak, tidak diimpor sebagian | E `test_truncated_report_is_rejected_not_partially_imported[*]` |
| TC-FAIL-11 | 20 blob acak | Ditolak | E `test_random_bytes_report_is_rejected` |
| TC-FAIL-12 | Basis data terkunci penulis lain | Gagal ≈5 s tanpa baris parsial; berhasil setelah dilepas | N `Locked_database_write_fails_cleanly_and_works_after_release` |
| TC-FAIL-13 | Berkas basis data rusak | Ditolak; berkas tidak ditimpa | N `Corrupted_database_file_is_refused_and_left_untouched_for_recovery` |
| TC-FAIL-14 | Aplikasi berhenti di tengah impor | Tanpa temuan parsial | N `Import_interrupted_by_app_exit_leaves_no_findings` |
| TC-FAIL-15 | Laporan yang impornya terputus diimpor lagi setelah restart | Berhasil | N `Import_interrupted_by_app_exit_can_be_imported_again_after_restart` |
| TC-FAIL-16 | Engine terputus saat analisis AI / job gagal model tidak tersedia | Pesan jelas, tidak ada analisis tersimpan, validasi tetap | N `Engine_connection_lost_during_ai_analysis_saves_nothing`, `Model_unavailable_job_failure_is_surfaced_and_saves_nothing` |

## Luring (OFF), keamanan (SEC), aksesibilitas (A11Y), kinerja (PERF), riset (RES), usabilitas (UX)
| ID | Kasus | Uji |
|---|---|---|
| TC-OFF-01 | Seluruh suite engine tanpa jaringan luar (network namespace, hanya loopback) | `unshare -n` + pytest (lokal) |
| TC-OFF-02 | Pembaruan basis pengetahuan dari internet ditolak di mode luring | N `Knowledge_base_update_from_internet_is_blocked_in_offline_workspace` |
| TC-OFF-03 | Model jarak jauh ditolak di mode luring | N `Remote_provider_needs_online_workspace_consent…` |
| TC-SEC-01 | Token sesi wajib, panjang, unik; skema non-Bearer ditolak | E `test_missing_token_rejected`, `test_wrong_token_rejected`, `test_token_is_long_and_unique`, `test_non_bearer_scheme_rejected`, `test_short_token_refused_by_middleware` |
| TC-SEC-02 | Host asing ditolak walau token benar; `localhost` tidak diterima | E `test_foreign_host_rejected_even_with_token`, `test_localhost_name_is_not_accepted` |
| TC-SEC-03 | Rahasia/kredensial tidak di DB, audit, log | N `Remote_provider_…` ; E `test_secrets_are_redacted_even_for_local_models` |
| TC-SEC-04 | Rahasia di temuan dan bukti tidak masuk ekspor atau audit | N `Secrets_in_findings_and_evidence_do_not_reach_exports_or_audit_log`; `PerformanceTests` (2.000 rahasia) |
| TC-SEC-05 | Judul laporan tidak dapat mengarahkan path ekspor keluar workspace | N `Report_title_cannot_steer_the_export_path_outside_the_workspace` |
| TC-SEC-06 | Teks pencarian berbahaya diperlakukan sebagai data | N `Hostile_search_text_is_data_not_sql[*]` |
| TC-SEC-07 | Path di luar workspace dan symlink ditolak | N `Workspace_paths_cannot_escape_the_root`; E `test_symlink_escaping_workspace_is_rejected`, `test_bad_paths` |
| TC-SEC-08 | Pemindaian statis kode (Bandit, Semgrep) | manual-otomatis lokal, hasil di [test-execution-report](test-execution-report.md) §5 |
| TC-A11Y-01 | Setiap kontrol interaktif yang tampil punya nama aksesibel dan dapat difokuskan, di 25 layar | D `Every_visible_control_on_every_screen_has_an_accessible_name_and_is_focusable` |
| TC-A11Y-02 | Kontras WCAG 2.1 (teks 4,5:1, non-teks 3:1) kedua tema dan kertas laporan | `tools/qa/contrast.py` |
| TC-PERF-01 | Desktop: 2.000 temuan, 200 keputusan, kueri, ikhtisar, laporan, 4 ekspor | N `Large_workspace_queries_reports_and_exports` |
| TC-PERF-02 | Engine: parsing SARIF 20.000 hasil, TOPSIS 5.000 | E `test_engine_benchmarks` |
| TC-PERF-03 | Engine: sensitivitas TOPSIS n = 100/200/400 | E `test_engine_benchmarks` |
| TC-RES-01 | Dataset riset dapat dibangun ulang identik | Bangun ulang + `lab.extended` (lokal) |
| TC-RES-02 | Metrik tambahan dihitung dari rekaman, rumus diuji dengan tangan | E `test_extended_classification_by_hand`, `test_triage_metrics_by_hand`, `test_mcnemar_and_ranking_by_hand` |
| TC-UX-01 | Label status remediasi di daftar temuan untuk 6 status | D `Finding_list_shows_a_label_not_a_database_code_for_every_remediation_status[*]` |
| TC-UX-02 | Penyusun laporan mempertahankan pengaturan setelah kembali dari pratinjau | D `Report_builder_keeps_settings_and_report_after_returning_from_preview` |
| TC-UX-03 | Uji tugas T1–T9 dan SUS dengan peserta | manual — [instruments](instruments/) |
