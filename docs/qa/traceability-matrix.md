# Matriks Keterlacakan Kebutuhan (RTM)

> 2026-12-23. Kebutuhan diambil dari prinsip inti dan ruang lingkup ([01](../01-visi-dan-ruang-lingkup.md) §5–§7), keamanan ([07](../07-keamanan-dan-privasi.md)), AI ([15](../15-ai-intelligence-engine.md)), laporan dan remediasi ([17](../17-laporan-dan-remediasi.md)), serta batasan proyek yang dinyatakan pemilik. Proyek belum memiliki ID kebutuhan formal; ID REQ-xx di bawah dibuat untuk matriks ini.
> Status: **Lulus** = semua uji terkait dieksekusi dan lulus; **Sebagian** = ada uji lulus tetapi cakupan belum lengkap atau ada cacat terbuka; **Gagal** = uji dieksekusi dan gagal; **Belum** = belum ada uji yang dieksekusi. Hasil eksekusi: [test-execution-report](test-execution-report.md).

| ID | Kebutuhan | Sumber | Uji (kasus di [test-cases](test-cases.md)) | Status |
|---|---|---|---|---|
| REQ-01 | Setiap impor terikat penugasan berizin aktif dan aturan cakupan | 01 §5.6 | TC-IMP-03, TC-IMP-04, TC-PRJ-01…03 | Lulus |
| REQ-02 | Aplikasi tidak memindai, mengeksploitasi, atau menyerang target | 01 §8, ADR-0002 | TC-SEC-07 (inventaris alat tidak menjalankan alat), tinjauan kode | Sebagian (dibuktikan oleh desain dan satu uji; tidak dapat dibuktikan lengkap dengan uji) |
| REQ-03 | Setiap temuan menyimpan provenance (berkas, hash, alat, versi, waktu) | 01 §5.1 | TC-IMP-01, TC-IMP-02, TC-DB-01 | Lulus |
| REQ-04 | Laporan rusak/tidak didukung ditolak tanpa impor sebagian | 04 §5 | TC-IMP-05…09, TC-FAIL-10, TC-FAIL-11 | Lulus |
| REQ-05 | Status Terkonfirmasi/Perbaikan terverifikasi hanya oleh manusia dengan alasan dan bukti | 01 §5.2, ADR-0004 | TC-VAL-01…03 | Lulus |
| REQ-06 | Bukti yang integritasnya gagal terdeteksi dan tidak dipakai sebagai dasar keputusan | 07, 01 §5.1 | TC-FAIL-01 (hilang), TC-FAIL-02 (laporan), TC-FAIL-03 (keputusan) | Gagal (DEF-QA-02; deteksi dan pelabelan lulus) |
| REQ-07 | Keluaran AI tidak pernah mengubah status validasi; dipisah sebagai hipotesis | 01 §5.9, ADR-0021 | TC-AI-01…04, TC-RPT-01 | Lulus |
| REQ-08 | Keluaran AI harus berbasis bukti; respons tidak valid diperbaiki sekali lalu ditolak | ADR-0021 | TC-AI-05, TC-FAIL-05…09 | Lulus |
| REQ-09 | Pemrosesan lokal secara default; penyedia jarak jauh hanya dengan persetujuan, tidak di mode luring | 01 §5.7, ADR-0013 | TC-AI-06, TC-OFF-01…03 | Lulus |
| REQ-10 | Kredensial tidak disimpan sebagai teks biasa | ADR-0015 | TC-SEC-03 (kredensial hanya di header, tidak di DB/audit) | Lulus |
| REQ-10b | Dependensi tanpa kerentanan diketahui | 07 | `dotnet list package --vulnerable`, pip-audit | Sebagian (.NET bersih; DEF-QA-12 audit CI rusak, DEF-QA-13 Pillow dev) |
| REQ-11 | Engine hanya di loopback dengan token sesi | ADR-0010 | TC-SEC-01, TC-SEC-02 | Lulus |
| REQ-12 | Prioritas transparan: severity terpisah, penjelasan per temuan, sensitivitas | ADR-0022 | TC-PRI-01…04, TC-PERF-03 | Sebagian (DEF-QA-05 skor tidak tampil di daftar, DEF-QA-07 kinerja sensitivitas) |
| REQ-13 | Remediasi hanya untuk temuan tervalidasi; Terselesaikan butuh bukti per temuan dan persetujuan | 17 §2, ADR-0024 | TC-REM-01…03, TC-DB-02 | Sebagian (aturan lulus; DEF-QA-02 bukti rusak, DEF-QA-04 label, DEF-QA-11 jalur validasi terpisah) |
| REQ-14 | Laporan 17 bagian; tervalidasi/belum diverifikasi/AI dipisah; berversi dengan hash | 17 §1, ADR-0023 | TC-RPT-01…04 | Sebagian (isi dan ekspor lulus; DEF-QA-06 penyusun kehilangan pengaturan) |
| REQ-15 | Ekspor PDF, DOCX, JSON, CSV; rahasia dan path lokal disamarkan | 17 §1 | TC-RPT-02, TC-SEC-04, TC-SEC-05, TC-FAIL-04 | Lulus (penyamaran berbasis pola; lihat batasan) |
| REQ-16 | Ikhtisar dari data tersimpan, tidak di-hardcode | 17 §3 | TC-DASH-01 | Lulus |
| REQ-17 | Jejak audit utuh dan tidak dapat diubah | 07 | TC-DB-03, TC-DB-04 | Lulus |
| REQ-18 | Ketahanan basis data: terkunci, rusak, impor terputus | QA | TC-FAIL-12…15 | Sebagian (DEF-QA-10 di Windows) |
| REQ-19 | Aksesibilitas WCAG 2.1 AA | 01 §5.5 | TC-A11Y-01, TC-A11Y-02 | Sebagian (kontras lulus; 6 kontrol tanpa nama, DEF-QA-09; tanpa uji pembaca layar) |
| REQ-20 | Kinerja pada volume besar | QA | TC-PERF-01…03 | Sebagian (DEF-QA-07) |
| REQ-21 | Tidak mengklaim platform yang belum diuji | 01 §8 | Matriks CI 3 OS | Sebagian (CI saja, tanpa uji manual) |
| REQ-22 | Riset dapat direproduksi (seed, versi, hash dataset) | 01 §5.8 | TC-RES-01 (rekonstruksi dataset), TC-RES-02 | Lulus |
| REQ-23 | Tidak memalsukan hasil; fitur belum dibangun diberi label | 01 §5.10 | Heuristik UX-01, UX-06 | Sebagian (DEF-QA-05, DEF-QA-08 teks basi) |
| REQ-24 | Antarmuka dapat dipakai untuk 9 alur utama | QA | Uji usabilitas T1–T9, SUS | Belum (tidak ada peserta) |

## Status 0.2.0 (24 Des 2026)
Bukti: CI build-desktop run 51547448740 dan test-ai-engine run 51547448879 (commit `3641bd0`), register cacat §Status 0.2.0, dan laporan audit [../audit/final-audit-0.2.0.md](../audit/final-audit-0.2.0.md). Kolom status di tabel atas tetap sebagai catatan 23 Desember.

| REQ | Status 0.2.0 | Dasar perubahan |
|---|---|---|
| REQ-06 | Lulus | DEF-QA-02 diperbaiki; `Evidence_with_failed_integrity_cannot_back_a_confirmation` |
| REQ-10b | Sebagian | Runtime bersih (DEF-QA-12 diperbaiki); DEF-QA-13 diterima sementara |
| REQ-12 | Lulus | DEF-QA-05 dan DEF-QA-07 diperbaiki |
| REQ-13 | Lulus | DEF-QA-02, 04, 11 diperbaiki |
| REQ-14 | Lulus | DEF-QA-06 diperbaiki |
| REQ-18 | Lulus | DEF-QA-10 diperbaiki; uji berjalan juga di Windows |
| REQ-19 | Sebagian | DEF-QA-09 diperbaiki; uji pembaca layar oleh manusia belum ada (AUD-10) |
| REQ-20 | Lulus untuk volume yang diuji | DEF-QA-07 diperbaiki; analisis AI lambat di CPU (AUD-12) |
| REQ-21 | Gagal | Dokumen menyebut Windows 10/11, padahal uji hanya di Windows Server 2025 (AUD-02) |
| REQ-23 | Gagal | Layar sambutan menyebut SHAP/LIME (AUD-04); DEF-QA-05 dan 08 diperbaiki |
| REQ-24 | Belum | Tanpa peserta (AUD-03) |
| Lainnya | Tidak berubah | REQ-01…05, 07…11, 15…17, 22 tetap Lulus; REQ-02 tetap Sebagian |
