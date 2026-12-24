# 02 — Software Requirement Specification

> Versi produk: 0.2.0 · Format mengikuti struktur ISO/IEC/IEEE 29148 secara ringkas · Status verifikasi per 24 Des 2026

## 1. Pendahuluan
### 1.1 Tujuan
Dokumen ini menyatakan kebutuhan perangkat lunak CyberNalar 0.2.0 yang dapat diverifikasi. Setiap kebutuhan diberi kode, dirujukkan ke kebutuhan di [matriks keterlacakan QA](../qa/traceability-matrix.md) (REQ-xx), dan diberi status verifikasi berdasarkan uji yang benar-benar dieksekusi di CI untuk commit `3641bd0`.

### 1.2 Status verifikasi
- **Lulus:** uji terkait dieksekusi dan lulus.
- **Sebagian:** ada uji lulus, tetapi cakupannya belum lengkap.
- **Gagal:** kebutuhan tidak terpenuhi oleh implementasi atau dokumen rilis.
- **Belum:** belum ada uji yang dieksekusi.

### 1.3 Definisi
- **Temuan:** hasil alat yang sudah dinormalkan.
- **Hipotesis AI:** saran model tentang temuan, tidak mengikat.
- **Validasi:** keputusan analis manusia dengan alasan.
- **Workspace:** basis data SQLite dan folder berkas di perangkat pengguna.
- **Engine:** proses Python lokal yang melayani impor, AI, basis pengetahuan, dan prioritas.

## 2. Deskripsi umum
Aplikasi desktop (Avalonia, .NET 10) dengan engine lokal (Python 3.12, FastAPI) yang dijalankan aplikasi sebagai proses anak. Satu pengguna per workspace. Platform yang diuji otomatis: Windows Server 2025 (`windows-2025`, `windows-latest`), macOS 15 arm64, dan Ubuntu (build dan uji saja, tanpa paket rilis). Arsitektur: [04](04-arsitektur-sistem.md).

## 3. Kebutuhan fungsional
| Kode | Kebutuhan | REQ | Status 0.2.0 | Bukti |
|---|---|---|---|---|
| FR-01 | Pengguna dapat membuat, membuka, dan mengatur workspace lokal, termasuk retensi arsip dan mode offline | — | Lulus | Uji UI navigasi dan tangkapan layar 04 dan 24 |
| FR-02 | Pengguna dapat membuat, mengubah, dan mengarsipkan proyek dengan otorisasi asesmen (pemberi izin, masa berlaku, jenis asesmen, dokumen izin opsional dengan hash) | REQ-01 | Lulus | TC-PRJ-01…03 |
| FR-03 | Pengguna dapat mendaftarkan aset (6 jenis) dan aturan cakupan Include/Exclude; Exclude selalu menang | REQ-01 | Lulus | TC-IMP-03, TC-IMP-04 |
| FR-04 | Pengguna dapat membuat asesmen (5 domain), termasuk asesmen verifikasi remediasi | — | Lulus | `Assessment_requires_authorization_for_its_domain`, `Cancellation_is_tracked_in_assessment_history` |
| FR-05 | Sistem mengimpor 22 format laporan, mendeteksi format otomatis, dan menolak berkas rusak atau tidak didukung tanpa impor sebagian | REQ-04 | Lulus | TC-IMP-05…09, TC-FAIL-10, TC-FAIL-11; fixture per importer |
| FR-06 | Sistem menyimpan provenance setiap temuan: berkas, SHA-256, alat, versi, waktu | REQ-03 | Lulus | TC-IMP-01, TC-IMP-02, TC-DB-01 |
| FR-07 | Sistem menggabungkan duplikat dengan sidik jari dan mengkarantina hasil di luar cakupan atau di luar masa otorisasi | REQ-01 | Lulus | TC-IMP-03, TC-IMP-04 |
| FR-08 | Sistem menyamarkan rahasia saat impor (kunci, token, kata sandi, kunci privat, header cookie dan otorisasi, nilai env IaC) | REQ-15 | Lulus | `test_import_safety.py`, uji importer 0.2 |
| FR-09 | Pengguna dapat melihat, menyaring, mengurutkan, dan mengelompokkan temuan; hipotesis AI dan validasi tampil di kolom terpisah | REQ-07 | Lulus | Uji UI daftar temuan |
| FR-10 | Pengguna dapat menetapkan status validasi (8 status) dengan alasan wajib dan bukti pendukung | REQ-05 | Lulus | TC-VAL-01…03 |
| FR-11 | Bukti yang verifikasi hash terakhirnya gagal ditolak sebagai dasar keputusan | REQ-06 | Lulus | `Evidence_with_failed_integrity_cannot_back_a_confirmation` (DEF-QA-02 diperbaiki) |
| FR-12 | Pengguna dapat menambah catatan atau lampiran bukti; lampiran di-hash SHA-256 dan dapat diverifikasi ulang | REQ-06 | Lulus | TC-FAIL-01…03 |
| FR-13 | Sistem menghasilkan hipotesis AI terstruktur yang setiap pernyataannya merujuk bukti (E-n) atau rujukan (R-n); keluaran tidak valid diperbaiki sekali lalu ditolak | REQ-08 | Lulus | TC-AI-05, TC-FAIL-05…09 |
| FR-14 | Hipotesis AI tidak pernah mengubah status validasi | REQ-07 | Lulus | TC-AI-01…04 |
| FR-15 | Analisis AI disimpan berversi (model, prompt, waktu) dan dapat ditinjau analis | REQ-08 | Lulus | `Finding_analysis_is_versioned_with_references_and_never_changes_validation` |
| FR-16 | Pengguna dapat memuat sumber basis pengetahuan dari berkas, membangun indeks, dan rujukan menyebut sumber@versi | — | Lulus | `test_kb.py` |
| FR-17 | Sistem menghitung peringkat prioritas TOPSIS (atau prio-v1) dengan kriteria terpisah dari keparahan, penjelasan per temuan, dan analisis sensitivitas | REQ-12 | Lulus | TC-PRI-01…04; DEF-QA-05 dan DEF-QA-07 diperbaiki |
| FR-18 | Item remediasi hanya untuk temuan tervalidasi; status Resolved hanya lewat verifikasi berbukti dan persetujuan | REQ-13 | Lulus | TC-REM-01…03, TC-DB-02; DEF-QA-04 dan DEF-QA-11 diperbaiki |
| FR-19 | Laporan disusun dari isi beku, berversi dengan hash, dengan bagian terverifikasi, belum diverifikasi, dan AI yang terpisah; 4 templat | REQ-14 | Lulus | TC-RPT-01…04; DEF-QA-06 diperbaiki |
| FR-20 | Laporan diekspor ke PDF, DOCX, JSON, CSV dengan rahasia dan path lokal disamarkan | REQ-15 | Lulus | TC-RPT-02, TC-SEC-04, TC-SEC-05, TC-FAIL-04 |
| FR-21 | Ikhtisar menampilkan metrik yang dihitung dari basis data, tanpa nilai hardcoded | REQ-16 | Lulus | TC-DASH-01 |
| FR-22 | Setiap perubahan tercatat di log audit berantai hash yang dapat diverifikasi | REQ-17 | Lulus | TC-DB-03, TC-DB-04 |
| FR-23 | Pengguna dapat membuat cadangan (opsional terenkripsi) dan memulihkannya | REQ-18 | Lulus | `Plain_backup_restores_previous_state`, `Encrypted_backup_needs_the_right_passphrase`, `Backup_from_another_workspace_is_rejected` |
| FR-24 | Pencarian global atas proyek, aset, asesmen, dan temuan | — | Lulus | Uji UI headless (tangkapan layar `31-command-palette`) |
| FR-25 | Layar impor menampilkan alat yang didukung, cara ekspor, versi terpasang tanpa menjalankan pemindaian, dan tingkat dukungan L0–L3 | REQ-02 | Lulus | TC-SEC-07, `SupportLevelsTests` |

## 4. Kebutuhan non-fungsional
| Kode | Kategori | Kebutuhan | REQ | Status 0.2.0 | Catatan |
|---|---|---|---|---|---|
| NFR-01 | Keamanan | Aplikasi tidak memindai, mengeksploitasi, atau menghubungi target | REQ-02 | Sebagian | Dibuktikan oleh desain, tinjauan kode, dan satu uji; tidak dapat dibuktikan lengkap dengan uji |
| NFR-02 | Keamanan | Engine hanya mendengarkan 127.0.0.1 dengan token sesi dan pemeriksaan Host | REQ-11 | Lulus | TC-SEC-01, TC-SEC-02 |
| NFR-03 | Privasi | Pemrosesan lokal secara bawaan; penyedia jarak jauh hanya dengan persetujuan per proyek dan tidak pernah dalam mode offline | REQ-09 | Lulus | TC-AI-06, TC-OFF-01…03 |
| NFR-04 | Keamanan | Kredensial tidak disimpan sebagai teks biasa dan tidak masuk basis data, log, atau audit | REQ-10 | Lulus | TC-SEC-03. Kredensial hanya di memori proses (`SessionSecretStore`); penyimpanan di keychain OS (ADR-0015) belum diimplementasikan |
| NFR-05 | Keamanan | Dependensi runtime tanpa kerentanan diketahui | REQ-10b | Sebagian | Runtime bersih; DEF-QA-13 (dev) diterima sementara |
| NFR-06 | Keamanan | Data workspace terlindung saat disimpan | — | Belum | Tidak ada enkripsi basis data (AUD-07) |
| NFR-07 | Keandalan | Basis data terkunci, rusak, atau impor terputus ditangani tanpa kehilangan data | REQ-18 | Lulus | TC-FAIL-12…15; DEF-QA-10 diperbaiki di Windows |
| NFR-08 | Aksesibilitas | WCAG 2.1 AA | REQ-19 | Sebagian | Kontras dan nama aksesibel lulus otomatis; tanpa uji pembaca layar (AUD-10) |
| NFR-09 | Kinerja | Kueri, laporan, dan prioritas tetap responsif pada volume besar | REQ-20 | Lulus untuk volume yang diuji | Sensitivitas 2.000 temuan ≈ 1 s (pengukuran lokal; uji CI membatasi < 60 s); analisis AI 152–227 s per temuan di CPU (AUD-12) |
| NFR-10 | Kejujuran | Tidak mengklaim platform yang belum diuji | REQ-21 | Gagal | Windows 10/11 disebut tetapi tidak diuji (AUD-02) |
| NFR-11 | Kejujuran | Tidak memalsukan hasil; fitur belum dibangun diberi label | REQ-23 | Gagal | Layar sambutan menyebut SHAP/LIME (AUD-04) |
| NFR-12 | Reproduktibilitas | Eksperimen dapat direproduksi (seed, versi, hash dataset) | REQ-22 | Lulus | TC-RES-01, TC-RES-02 |
| NFR-13 | Usabilitas | Sembilan alur utama dapat diselesaikan pengguna sasaran | REQ-24 | Belum | Tanpa peserta (AUD-03) |
| NFR-14 | Distribusi | Paket rilis dengan checksum, SBOM, teks lisensi lengkap, dan atestasi provenance | — | Lulus | 8 aset cocok manifest; 81 komponen berteks lisensi; Rekor 4576357182 |
| NFR-15 | Distribusi | Paket rilis bertanda tangan kode | — | Belum | AUD-01 |
| NFR-16 | Lokalisasi | Antarmuka dan laporan berbahasa Inggris (keputusan rc.2) | — | Lulus | Tangkapan layar 0.2.0 |

## 5. Kebutuhan antarmuka
- **Pengguna:** antarmuka grafis desktop dengan tema terang dan gelap ([07](07-panduan-ui-ux.md)).
- **Perangkat lunak:** engine lokal lewat HTTP loopback ([06](06-api-ipc.md)); Ollama atau server OpenAI-compatible lewat HTTP. Penyimpan kredensial OS belum dipakai.
- **Berkas:** laporan alat dalam 22 format ([08](08-metodologi-asesmen.md) §4); ekspor PDF, DOCX, JSON, CSV.

## 6. Kebutuhan yang belum dipenuhi
NFR-06, NFR-10, NFR-11, NFR-13, NFR-15, ditambah sebagian NFR-01, NFR-05, dan NFR-08. Rencana koreksi dan kriteria penerimaannya ada di [laporan audit](../audit/final-audit-0.2.0.md).
