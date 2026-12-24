# Laporan Audit Akhir CyberNalar 0.2.0

> Tanggal: 24 Desember 2026 · Objek: CyberNalar 0.2.0 (tag `v0.2.0`, commit `3641bd0`; branch `feat/release` di `5a70f6c`), paket rilis GitHub, situs resmi, dokumentasi di `docs/`, dan data eksperimen `research/results/2026-12-20-qwen3-4b`.
> Pelaksana: Claude (Anthropic), atas permintaan pemilik proyek Samin Arizal.

## 1. Pernyataan independensi dan batas audit

**Audit ini bukan audit independen.** Pemeriksanya, Claude, juga menulis sebagian besar kode, uji, dan dokumentasi yang diperiksa. Pemeriksa yang ikut membangun cenderung melewatkan kesalahannya sendiri. Laporan ini sebaiknya dipakai sebagai **audit internal terstruktur**. Untuk keperluan yang mensyaratkan independensi, misalnya pernyataan siap produksi, penilaian tesis, atau klaim keamanan, diperlukan pemeriksa manusia yang tidak terlibat dalam pembangunan.

Batas lain:

- Tidak ada uji penetrasi, fuzzing, atau analisis biner terhadap engine dan paket rilis. Penilaian keamanan bersumber dari tinjauan kode, uji otomatis yang ada, dan konfigurasi CI.
- Aplikasi tidak dijalankan secara interaktif oleh pemeriksa. Bukti perilaku berasal dari uji unit, integrasi, dan UI headless di CI serta tangkapan layarnya.
- Berkas Figma tidak dibuka ulang dalam audit ini. Konsistensi desain dinilai dari laporan perbandingan visual yang sudah ada dan dari gambar acuan di `tests/visual/figma-reference/`. Interaktivitas prototipe Figma **tidak diverifikasi**.
- Angka di laporan ini dikutip dari log CI, berkas di repositori, dan rilis GitHub yang dirujuk. Tidak ada angka yang diperkirakan.

## 2. Ringkasan

| Tingkat | Jumlah |
|---|---|
| Critical | 0 |
| High | 6 |
| Medium | 7 |
| Low | 6 |
| Enhancement | 4 |

**Tidak ditemukan temuan Critical** dalam batas audit di atas. Artinya, tidak ada bukti kehilangan data, kebocoran data, atau hasil yang dipalsukan. Ketiadaan uji penetrasi berarti ini bukan jaminan bebas kerentanan.

**Keputusan kesiapan produksi: belum memenuhi kriteria.** CyberNalar 0.2.0 sudah diterbitkan di GitHub sebagai rilis stabil oleh pemilik proyek. Fungsinya lengkap dan teruji otomatis di tiga OS. Namun enam temuan High masih terbuka: paket belum bertanda tangan, klaim platform melebihi pengujian, belum ada uji usabilitas, ada klaim fitur SHAP/LIME yang tidak ada, dan bukti riset untuk RAG serta prioritas kontekstual belum memadai. Proyek ini menetapkan bahwa CyberNalar tidak boleh dinyatakan siap produksi sebelum semua kriteria penerimaan terverifikasi, sehingga label siap produksi **belum dapat** diberikan.

Pilihan bagi pemilik proyek, yang keputusannya ada pada pemilik:

1. Tetap sebagai rilis stabil, dengan semua temuan High dicantumkan di catatan rilis dan halaman unduh. Sebagian besar sudah tercantum; AUD-02 dan AUD-04 belum.
2. Menandai 0.2.0 sebagai pra-rilis di GitHub sampai AUD-01 sampai AUD-04 tertutup.

## 3. Bukti utama yang dipakai

| Bukti | Sumber | Hasil |
|---|---|---|
| Uji .NET unit dan integrasi | CI `build-desktop` run 51547448740, commit `3641bd0` | 157/157 lulus di Ubuntu, Windows, macOS |
| Uji UI headless | Run yang sama | 28/28 lulus di tiga OS; 29 layar × 2 tema ditangkap |
| Uji engine Python | CI `test-ai-engine` run 51547448879 | Ubuntu dan macOS 208 lulus; Windows 207 lulus dan 1 dilewati (uji symlink, perlu hak khusus di Windows); ruff dan mypy bersih; audit dependensi runtime bersih |
| Uji pasang, jalankan, dan hapus paket | `docs/release/package-verification.md` (release run 51547560791) | Windows 21/21 (runner `windows-2025`), macOS 15/15 (`macos-15` arm64) |
| Integritas rilis | Rilis GitHub v0.2.0 | 8 aset cocok dengan `release-manifest.json`; atestasi Sigstore index 4576357182 |
| Reproduktibilitas | Release run 51547560791 | Build .NET 254 berkas dan engine 3.802 berkas identik; installer dan DMG tidak identik |
| Lisensi pihak ketiga | SBOM CycloneDX, log `third_party_notices.py` | 81 komponen per platform; 0 tanpa lisensi; 0 tanpa teks lisensi |
| Cacat QA | `docs/qa/defect-register.md` §Status 0.2.0 | 11 dari 12 diperbaiki; DEF-QA-13 diterima sementara |
| Eksperimen A–D | `docs/qa/experimental-evaluation-report.md` | 309 unit berlabel, qwen3:4b, satu run |
| Usabilitas | `docs/qa/usability-evaluation-report.md` | Heuristik oleh satu evaluator (Claude); tanpa peserta; tanpa skor SUS |
| Kinerja | `docs/qa/performance-benchmark-report.md`, `docs/qa/evidence/perf-*.json` | Satu pengukuran per lingkungan |

## 4. Penilaian per area

| No | Area | Penilaian | Temuan |
|---|---|---|---|
| 1 | Kebutuhan fungsional | Sebagian besar terpenuhi; REQ-24 usabilitas belum diuji | AUD-03, AUD-08 |
| 2 | Lingkup produk | Sesuai keputusan (impor saja, tanpa pemindaian); satu klaim fitur tidak ada | AUD-04, AUD-14 |
| 3 | Arsitektur perangkat lunak | Memadai: Clean Architecture, engine loopback dengan token, kontrak IPC 1.3 tervalidasi skema | AUD-16 |
| 4 | Kualitas kode | Memadai dengan catatan: analyzer `latest-recommended`, nullable aktif, ruff dan mypy bersih, tanpa TODO, FIXME, atau `NotImplemented`; beberapa kelas besar; cakupan kode tidak diukur | AUD-09, AUD-15, AUD-16 |
| 5 | Desain basis data | Memadai: SQLite WAL, migrasi berversi dengan checksum, trigger aturan bisnis, `integrity_check`; tanpa enkripsi saat disimpan | AUD-07 |
| 6 | Kontrol keamanan dan privasi | Memadai untuk lingkup lokal; enkripsi saat disimpan dan uji keamanan independen belum ada | AUD-07, AUD-13 |
| 7 | Perilaku model AI | Pemisahan hipotesis dan keputusan teruji; kualitas hipotesis terbatas dan belum direview pakar | AUD-05 |
| 8 | Analisis berbasis bukti | Memadai: kutipan bukti diperiksa engine, rujukan menyebut sumber@versi, bukti gagal integritas ditolak (DEF-QA-02 diperbaiki) | — |
| 9 | Metodologi prioritas risiko | Implementasi TOPSIS transparan dengan analisis sensitivitas; validitas kriteria kontekstual belum teruji | AUD-06 |
| 10 | Konsistensi desain Figma | Sebagian: penyimpangan tercatat, tetapi persetujuan pemilik tidak tercatat; prototipe tidak diverifikasi | AUD-17 |
| 11 | Usabilitas | Belum memadai: tanpa peserta | AUD-03 |
| 12 | Aksesibilitas | Sebagian: kontras WCAG AA lulus otomatis, semua kontrol punya nama aksesibel; tanpa uji pembaca layar dan papan ketik oleh manusia | AUD-10 |
| 13 | Kinerja | Sebagian: kueri, laporan, dan sensitivitas memadai; analisis AI lambat di CPU | AUD-12 |
| 14 | Penanganan galat | Memadai: galat dapat dicoba ulang dibedakan (DEF-QA-01), basis data rusak tidak terkunci (DEF-QA-10), impor rusak ditolak tanpa sebagian | — |
| 15 | Hasil uji | Memadai untuk otomatis; tanpa ukuran cakupan dan tanpa uji manual | AUD-09, AUD-02 |
| 16 | Kompatibilitas platform | Belum memadai: klaim Windows 10/11 belum diuji | AUD-02 |
| 17 | Lisensi pihak ketiga | Memadai: SBOM dan teks lisensi lengkap; DEF-QA-13 di dependensi pengembangan | AUD-18 |
| 18 | Dokumentasi teknis | Sebagian: beberapa dokumen tertinggal dari implementasi | AUD-08 |
| 19 | Kontribusi riset | Sebagian: hasil negatif dilaporkan jujur; pertanyaan riset tentang RAG dan prioritas kontekstual belum terjawab | AUD-05, AUD-06 |
| 20 | Kesiapan rilis | Belum memenuhi kriteria siap produksi | AUD-01 sampai AUD-04, AUD-11, AUD-19 |

## 5. Temuan

### High

#### AUD-01 — Paket rilis belum ditandatangani dan belum dinotarisasi
- **Masalah:** Installer Windows tidak bertanda tangan Authenticode. Aplikasi macOS hanya bertanda tangan ad-hoc, tanpa Developer ID dan notarisasi.
- **Bukti:** `docs/release/release-approval-checklist.md` butir 9 ❌; `docs/release/install-windows.md` dan `install-macos.md`.
- **Modul:** Distribusi (`installer/`, `.github/workflows/release.yml`).
- **Dampak:** Pengguna harus melewati peringatan SmartScreen atau Gatekeeper. Di Windows 11 dengan Smart App Control aktif, installer diblokir sepenuhnya. Pengguna tidak dapat membedakan paket asli dari paket palsu kecuali mau memeriksa checksum atau atestasi. Di lingkungan terkelola, kebijakan sering melarang aplikasi tanpa tanda tangan.
- **Koreksi:** Beli sertifikat penandatanganan kode untuk Windows (atau gunakan layanan penandatanganan terkelola) dan keanggotaan Apple Developer Program. Tambahkan langkah tanda tangan, notarisasi, dan staple di workflow rilis dengan rahasia di GitHub Secrets.
- **Kriteria penerimaan:** `Get-AuthenticodeSignature` berstatus `Valid` pada installer; `spctl -a -vv` menerima aplikasi dengan sumber "Notarized Developer ID"; uji pasang di CI memeriksa keduanya; butir 9 checklist ✅.

#### AUD-02 — Klaim platform melebihi pengujian
- **Masalah:** Panduan instalasi, situs, dan manual pengguna menyebut dukungan Windows 10/11 x64. Paket rilis hanya diuji otomatis di runner `windows-2025` (Windows Server 2025), dan uji `build-desktop` di `windows-latest`. Belum ada uji di Windows 10 atau Windows 11 klien, uji manual di perangkat pengguna, atau uji di instalasi OS bersih. macOS diuji di `macos-15` arm64 saja.
- **Bukti:** `.github/workflows/release.yml` baris 47–49; `docs/release/package-verification.md` (lingkungan bukan OS bersih dan bukan perangkat pengguna); checklist butir 8 ❌.
- **Modul:** Distribusi, dokumentasi instalasi, situs resmi, manual pengguna.
- **Dampak:** Melanggar batasan proyek "Do not claim Windows or macOS compatibility until tested on the corresponding operating system". Perilaku di Windows klien bisa berbeda dari server, misalnya Smart App Control, SmartScreen, Credential Manager, dan profil pengguna.
- **Koreksi:** Uji manual di Windows 11 (misalnya T470) dan, bila diklaim, Windows 10, serta di macOS 15 dan 26 pada perangkat fisik, dengan protokol tertulis dan hasil tercatat. Sampai selesai, ubah teks persyaratan menjadi "diuji otomatis di Windows Server 2025 dan macOS 15 (Apple Silicon); Windows 10/11 belum diuji".
- **Kriteria penerimaan:** Laporan uji manual per OS dengan versi build OS, langkah, dan hasil pasang, jalankan, alur T1–T9, serta hapus. Teks persyaratan di panduan, situs, dan manual hanya menyebut OS yang sudah diuji.

#### AUD-03 — Belum ada evaluasi usabilitas dengan peserta
- **Masalah:** Uji tugas T1–T9 dan SUS belum dijalankan. Evaluasi heuristik dilakukan oleh satu evaluator yang juga pembangun.
- **Bukti:** `docs/qa/usability-evaluation-report.md` §1; `docs/qa/traceability-matrix.md` REQ-24 "Belum"; checklist butir 1 ⏳.
- **Modul:** Aplikasi desktop (semua alur), riset (Bab IV tesis).
- **Dampak:** Tidak ada dasar untuk menyatakan aplikasi dapat dipakai oleh analis sasaran. Bagian evaluasi usabilitas tesis belum dapat ditulis dengan data.
- **Koreksi:** Rekrut peserta sesuai protokol di `docs/qa/instruments/`, misalnya 5–8 mahasiswa atau praktisi keamanan. Dapatkan persetujuan tertulis, jalankan T1–T9, catat tingkat selesai, waktu, kesalahan, dan SEQ, lalu isi SUS. Mintalah 3–5 evaluator manusia memeriksa ulang temuan heuristik UX-01 sampai UX-09.
- **Kriteria penerimaan:** `tasks.csv` dan `sus.csv` dari sesi nyata; skor SUS dihitung dengan `tools/qa/sus_score.py`; laporan usabilitas bagian 5 terisi; REQ-24 berstatus Lulus atau Gagal berdasarkan data.

#### AUD-04 — Antarmuka mengklaim fitur SHAP/LIME yang belum ada
- **Masalah:** Layar sambutan menampilkan "AI hypotheses always come with explanatory factors (SHAP/LIME)". Model klasifikasi lokal dan penjelasan SHAP/LIME belum dibangun, sebagaimana diakui di layar New assessment.
- **Bukti:** `src/CyberNalar.Desktop/ViewModels/Root/WelcomeViewModel.cs` baris 13; `src/CyberNalar.Desktop/Views/Pages/AssessmentEditorView.axaml` baris 48; tangkapan layar `02-welcome` dan `09-assessment-new` dari run 51547448740.
- **Modul:** Desktop, layar sambutan.
- **Dampak:** Klaim kemampuan yang tidak ada di rilis stabil. Ini melanggar batasan "Do not invent ... capabilities" dan dapat menyesatkan penguji HKI, penguji tesis, atau pengguna.
- **Koreksi:** Ganti teks dengan yang sesuai implementasi, misalnya "AI hypotheses cite the finding's evidence and knowledge-base references". Tambahkan uji UI yang menolak kata SHAP/LIME di layar mana pun selama fitur belum ada.
- **Kriteria penerimaan:** Tidak ada teks SHAP/LIME di layar selain penjelasan "belum tersedia"; uji regresi lulus; tangkapan layar sambutan baru di manual dan situs.

#### AUD-05 — Evaluasi AI belum cukup untuk klaim kualitas
- **Masalah:**
  - Eksperimen memakai satu model (qwen3:4b), satu prompt, satu seed, dan satu run, dengan 309 unit dari satu benchmark sintetis Python dan dua pemindai SAST.
  - RAG (kondisi C) tidak berbeda signifikan dari tanpa AI (McNemar p = 0,180) dan lebih buruk dari B dalam FPR (0,941 vs 0,754).
  - B menyaring positif palsu tetapi membuang 13 dari 191 kerentanan nyata.
  - Review pakar atas rasional dan bukti belum dilakukan.
- **Bukti:** `docs/qa/experimental-evaluation-report.md` §3, §4, §9, §10.
- **Modul:** AI Intelligence Engine (`engines/security/app/ai`), basis pengetahuan RAG, kerangka eksperimen (`engines/security/lab`).
- **Dampak:** Tidak ada dasar empiris untuk menyatakan RAG meningkatkan triase, atau bahwa hipotesis AI aman dipakai tanpa review manusia. Desain aplikasi sudah mewajibkan review manusia, sehingga risiko produknya terkendali; risiko utamanya ada pada klaim riset.
- **Koreksi:**
  - Ulangi B dan C dengan beberapa seed atau run, serta minimal satu model lain (misalnya qwen2.5:7b), dengan koreksi uji berganda.
  - Tambahkan dataset dengan bahasa atau alat lain bila memungkinkan.
  - Jalankan review pakar sesuai protokol §9: dua penilai, sampel berstrata, dan kappa Cohen.
  - Laporkan hasil negatif RAG apa adanya.
- **Kriteria penerimaan:** Hasil multi-run dengan interval kepercayaan antar-run; kappa antar-penilai dilaporkan; klaim di tesis dan artikel hanya yang didukung uji statistik.

#### AUD-06 — Kontribusi kriteria kontekstual pada prioritas belum teruji
- **Masalah:**
  - Pada OWASP Benchmark tidak ada KEV, EPSS, atau kekritisan aset, sehingga TOPSIS identik dengan prio-v1 (Spearman 1,000).
  - Semua varian peringkat berada di bawah urutan acak dalam AP (0,50–0,55 vs 0,625).
  - Label yang dipakai ("kerentanan nyata") bukan ukuran risiko.
  - Di aplikasi 0.2.0 sendiri, snapshot CISA KEV dan FIRST EPSS belum diimplementasikan, sehingga kriteria bukti eksploitasi selalu dihitung sebagai data hilang (`docs/15` §5).
- **Bukti:** `docs/qa/experimental-evaluation-report.md` §6 "Hasil negatif utama" dan §10.
- **Modul:** Prioritisasi (`engines/security/app/prioritization/mcdm.py`), eksperimen D.
- **Dampak:** Pertanyaan riset tentang manfaat prioritas kontekstual (kondisi D) belum dapat dijawab dengan data yang ada. Implementasinya benar dan transparan, tetapi manfaatnya belum terbukti.
- **Koreksi:** Susun dataset dengan kriteria kontekstual nyata, misalnya temuan SCA dengan CVE yang punya status KEV dan EPSS pada beberapa aset dengan kekritisan berbeda. Tetapkan label prioritas oleh pakar (urutan rujukan) dan ukur NDCG atau Kendall tau terhadap rujukan itu.
- **Kriteria penerimaan:** Eksperimen D dijalankan pada data dengan variasi KEV, EPSS, dan kekritisan; metrik peringkat terhadap urutan rujukan pakar dilaporkan dengan interval kepercayaan; kesimpulan tesis mengikuti hasilnya, positif maupun negatif.

### Medium

#### AUD-07 — Data workspace tidak dienkripsi saat disimpan
- **Masalah:** Basis data SQLite dan salinan berkas di workspace (temuan, potongan kode, bukti, dokumen izin) disimpan tanpa enkripsi. Hanya cadangan yang dapat dienkripsi (AES-256-GCM). Keputusan enkripsi saat disimpan masih tercatat terbuka.
- **Bukti:** `docs/07-keamanan-dan-privasi.md` §3 ("dievaluasi Phase 1 ❓"); layar Preferences (cadangan opsional terenkripsi).
- **Modul:** Infrastruktur persistensi, workspace.
- **Dampak:** Pada perangkat tanpa enkripsi disk, siapa pun yang mendapat akses berkas dapat membaca hasil asesmen yang sensitif.
- **Koreksi:** Putuskan lewat ADR antara dua pilihan: (a) enkripsi basis data, misalnya SQLCipher atau enkripsi tingkat berkas dengan kunci di penyimpan kredensial OS, atau (b) mensyaratkan dan memeriksa enkripsi disk OS (BitLocker atau FileVault) dengan peringatan di layar workspace.
- **Kriteria penerimaan:** ADR diterima; pilihan diimplementasikan dan diuji; docs/07 diperbarui tanpa tanda ❓.

#### AUD-08 — Dokumentasi tertinggal dari implementasi 0.2.0
- **Masalah:**
  - `docs/qa/traceability-matrix.md` (23 Desember) masih menandai REQ-06 "Gagal (DEF-QA-02)" dan beberapa kebutuhan "Sebagian" karena cacat yang sudah diperbaiki di 0.2.0.
  - `docs/07` menyebut `app.db`/`engine.db` dan MAUI.
  - ADR-0017 menyatakan runtime yang dibundel Python 3.13, padahal rilis membundel CPython 3.12.13 dan `requires-python` adalah `>=3.12,<3.14`.
  - ADR-0015 (kunci API di penyimpan kredensial OS) berstatus diterima, dan `docs/07` §3 menyebut kunci disimpan di Windows Credential Manager atau macOS Keychain. Implementasinya, `SessionSecretStore` (`AiRepository.cs` baris 423–440), hanya menyimpan kunci di memori proses, dan komentar kodenya menyatakan keychain belum diimplementasikan. Perilaku ini aman, tetapi dokumentasinya keliru. Layar AI model dan situs sudah menyebutnya dengan benar. Manual pengguna versi awal mengulang klaim keliru ini dan sudah diperbaiki.
  - ADR-0003, 0004, 0005, 0006, 0007, dan 0009 masih berstatus Proposed walaupun sudah diterapkan; ADR-0019 dan 0024 tidak punya baris status.
  - `docs/architecture/data-dictionary.md` dan `erd.mmd` terakhir dibangkitkan dari migrasi 0001 (commit `0d308f6`). Tabel dan kolom dari migrasi 0002–0005 tidak ada di dalamnya, dan CI tidak memeriksa kesesuaiannya. Di branch audit ini keduanya sudah dibangkitkan ulang: 47 tabel, 3 view, 38 pemicu.
- **Bukti:** Berkas yang disebut; `docs/release/README.md` baris 23; `engines/security/pyproject.toml` baris 7; `git log -- docs/architecture/data-dictionary.md`.
- **Modul:** Dokumentasi.
- **Dampak:** Pembaca, termasuk penguji tesis dan HKI, menerima gambaran yang tidak sesuai kode.
- **Status di branch `docs/final-0.2.0`:** matriks keterlacakan mendapat bagian "Status 0.2.0", docs/07 §3 dikoreksi, serta kamus data dan ERD dibangkitkan ulang. Status ADR dan pemeriksaan CI belum diubah karena menyangkut keputusan pemilik.
- **Koreksi:** Perbarui matriks keterlacakan dengan bukti CI 0.2.0, revisi docs/07, buat ADR baru yang menggantikan ADR-0017 dengan keputusan Python 3.12, dan tambahkan pemeriksaan CI yang membangkitkan ulang kamus data serta ERD lalu gagal bila berbeda.
- **Kriteria penerimaan:** Setiap status di matriks merujuk run CI 0.2.0; tidak ada rujukan MAUI atau `app.db` di dokumen yang masih berlaku; ADR runtime Python sesuai `release.yml`; CI gagal bila kamus data tidak sesuai migrasi.

#### AUD-09 — Cakupan kode tidak diukur
- **Masalah:** Tidak ada pengukuran cakupan baris atau cabang untuk .NET maupun Python.
- **Bukti:** Tidak ada `coverlet`, `--collect`, `pytest-cov`, atau `--cov` di `.github/workflows/*.yml` maupun `pyproject.toml`.
- **Modul:** Uji (`tests/`, `engines/security/tests`), CI.
- **Dampak:** Kecukupan uji tidak dapat dinyatakan secara kuantitatif. Bagian yang tidak teruji tidak terlihat.
- **Koreksi:** Tambahkan coverlet (XPlat Code Coverage) dan pytest-cov di CI, terbitkan ringkasan, lalu tetapkan ambang awal sesuai hasil pertama.
- **Kriteria penerimaan:** Laporan cakupan per lapisan tersedia di setiap run CI; ambang ditetapkan dan gagal di bawahnya.

#### AUD-10 — Aksesibilitas belum diuji oleh manusia
- **Masalah:** Kontras dan nama aksesibel diuji otomatis. Uji dengan pembaca layar (Narrator, VoiceOver) dan navigasi papan ketik penuh belum dilakukan.
- **Bukti:** `docs/qa/usability-evaluation-report.md` §4; matriks REQ-19.
- **Modul:** Desktop.
- **Dampak:** Kepatuhan WCAG 2.1 AA belum dapat diklaim.
- **Koreksi:** Uji alur T1–T9 dengan Narrator di Windows dan VoiceOver di macOS, serta hanya dengan papan ketik. Catat kontrol yang tidak terbaca atau tidak terjangkau.
- **Kriteria penerimaan:** Laporan uji aksesibilitas manual per OS; tidak ada hambatan yang menghentikan alur utama.

#### AUD-11 — Tata kelola branch dan rilis
- **Masalah:** Rilis dibuat dari branch fitur. `main` tertinggal 120 commit dari `feat/release` dan tidak diproteksi; tidak ada aturan review atau status check wajib.
- **Bukti:** `gh api repos/saminarizal/cybernalar/compare/main...feat/release` (ahead_by 120); proteksi branch `main`: "Branch not protected".
- **Modul:** Repositori dan CI.
- **Dampak:** Sumber kebenaran kode tidak jelas. Perubahan dapat masuk tanpa CI hijau, dan tag rilis tidak terhubung ke branch utama.
- **Koreksi:** Gabungkan `feat/release` ke `main` lewat pull request. Aktifkan proteksi `main` dengan status check wajib (`build-desktop`, `test-ai-engine`). Rilis berikutnya dari `main` atau dari branch `release/*` yang dibuat dari `main`.
- **Kriteria penerimaan:** `main` memuat commit `3641bd0`; proteksi aktif; workflow rilis menolak tag yang bukan turunan `main`.

#### AUD-12 — Analisis AI lambat di perangkat tanpa GPU
- **Masalah:** Median waktu analisis per temuan 151,8 s (B) dan 226,8 s (C) dengan qwen3:4b di runner 4 vCPU tanpa GPU. Analisis 309 temuan memakan 13–20 jam. Kinerja di perangkat sasaran, misalnya T470 dengan i7-7600U dua inti, belum diukur.
- **Bukti:** `docs/qa/experimental-evaluation-report.md` §7.
- **Modul:** AI Intelligence Engine, layar AI Analyst.
- **Dampak:** Analisis AI untuk volume temuan besar tidak praktis di laptop biasa.
- **Koreksi:** Ukur di T470. Tampilkan perkiraan waktu sebelum analisis massal. Pertimbangkan analisis hanya untuk temuan prioritas atau model yang lebih kecil, dengan evaluasi ulang mutunya.
- **Kriteria penerimaan:** Angka waktu di perangkat sasaran tercatat; layar AI Analyst menampilkan perkiraan waktu berdasarkan pengukuran.

#### AUD-13 — Belum ada uji keamanan independen
- **Masalah:** Uji keamanan yang ada berupa uji unit dan integrasi, misalnya XML aman, penyamaran rahasia, token engine, prompt injection pada analisis, dan symlink. Belum ada fuzzing importer, uji penetrasi API engine lokal, atau tinjauan kode keamanan oleh pihak lain.
- **Bukti:** `engines/security/tests/test_import_safety.py`, `test_ai_analysis.py`, `test_jobs_api.py`; tidak ada konfigurasi fuzzing di repositori.
- **Modul:** Engine (importer, API IPC), Desktop (pemrosesan berkas).
- **Dampak:** Laporan alat adalah masukan tidak tepercaya dalam jumlah besar. Pengurai yang belum di-fuzz dapat memiliki kasus tepi yang belum diketahui.
- **Koreksi:** Tambahkan fuzzing berbasis properti (Hypothesis atau atheris) untuk 22 importer, uji API engine (token salah, Host header, ukuran body), dan minta tinjauan keamanan dari pihak lain.
- **Kriteria penerimaan:** Fuzzing berjalan di CI dengan korpus awal dari fixture; tidak ada crash yang belum ditangani; laporan tinjauan pihak lain tersedia.

### Low

#### AUD-14 — Teks antarmuka basi tentang "phase"
- **Masalah:** Beberapa teks masih merujuk fase pengembangan:
  - Penyiapan workspace: "This phase does not use API keys yet. When integrations are available, keys are stored in the operating system credential store". Kunci API penyedia model sudah didukung, tetapi hanya disimpan di memori selama sesi; penyimpan kredensial OS belum dipakai.
  - Status engine: "Not needed by this phase's modules".
  - Tooltip menu: "This module is built in a later phase".
  - Kemampuan aset: "Importer: next phase".
- **Bukti:** `WorkspaceSetupView.axaml` baris 32; `ShellViewModel.cs` baris 26, 234–235; `CapabilityViewModel.cs` baris 12.
- **Modul:** Desktop.
- **Dampak:** Membingungkan pengguna dan tidak sesuai produk rilis.
- **Koreksi:** Ganti dengan teks yang menjelaskan keadaan sekarang. Hapus cabang "planned" bila tidak lagi dipakai.
- **Kriteria penerimaan:** Tidak ada kata "phase" di teks antarmuka; uji regresi teks lulus.

#### AUD-15 — Gaya hardcoded di luar token desain
- **Masalah:** Ada 20 warna hex langsung di `ReportPreviewView.axaml` dan 48 nilai `FontSize` literal di 10 berkas tampilan, di luar skala tipografi token.
- **Bukti:** Hasil `grep` atas `src/CyberNalar.Desktop/Views` pada commit `5a70f6c`.
- **Modul:** Desktop (Views, Styles).
- **Dampak:** Melanggar batasan "Avoid ... duplicated styling". Pratinjau laporan sengaja meniru kertas terang, tetapi nilainya tetap sebaiknya menjadi token bernama.
- **Koreksi:** Buat token `report.paper.*` dan kelas tipografi untuk ukuran yang dipakai berulang, lalu ganti literal.
- **Kriteria penerimaan:** Pemeriksaan CI menolak hex dan `FontSize` literal di `Views/` kecuali yang dikecualikan secara eksplisit.

#### AUD-16 — Beberapa kelas terlalu besar
- **Masalah:** `ReportBuilder.cs` 752 baris, `importers/base.py` 662, `ReportViewModels.cs` 594, `PdfReportRenderer.cs` 565, dan `Controls.axaml` 662.
- **Bukti:** `wc -l` pada commit `5a70f6c`.
- **Modul:** Application (laporan), Engine (importer), Desktop.
- **Dampak:** Melanggar batasan "Avoid ... oversized classes" dan mempersulit pemeliharaan.
- **Koreksi:** Pecah per tanggung jawab, misalnya pembangun per bagian laporan, utilitas normalisasi, dan penyamaran importer terpisah, tanpa mengubah perilaku dan dijaga oleh uji yang ada.
- **Kriteria penerimaan:** Tidak ada berkas kode di atas batas yang ditetapkan, misalnya 400 baris, kecuali dengan alasan tercatat; semua uji tetap lulus.

#### AUD-17 — Penyimpangan dari Figma tanpa catatan persetujuan
- **Masalah:**
  - Papan remediasi disusun 3 × 2, sedangkan Figma 18 memakai 4 kolom.
  - Penyusun laporan mengizinkan temuan belum terverifikasi masuk ke bagian terpisah yang berlabel, sedangkan Figma 19 menyatakan temuan itu tidak pernah masuk laporan.
  - Kedua penyimpangan tercatat di laporan fase, tetapi persetujuan pemilik tidak tercatat.
- **Bukti:** `docs/reporting-remediation-report.md` §4; temuan heuristik UX-09.
- **Modul:** Desktop (Remediation, Reports).
- **Dampak:** Bertentangan dengan batasan "Do not independently redesign approved UI components". Perubahan aturan isi laporan juga menyentuh prinsip pemisahan temuan terverifikasi.
- **Koreksi:** Minta keputusan pemilik untuk setiap penyimpangan, lalu catat di ADR atau `docs/08`, atau kembalikan ke desain Figma.
- **Kriteria penerimaan:** Setiap penyimpangan punya keputusan tercatat; Figma atau aplikasi diperbarui agar sama.

#### AUD-18 — DEF-QA-13 diterima sementara
- **Masalah:** CVE-2026-137940 pada Pillow di grup dependensi pengembangan (lewat pymcdm dan matplotlib) belum punya versi perbaikan. Audit CI mengabaikan ID itu.
- **Bukti:** `docs/qa/defect-register.md` §Status 0.2.0; `.github/workflows/test-ai-engine.yml`.
- **Modul:** Lingkungan pengembangan engine (tidak ikut paket).
- **Dampak:** Rendah. Hanya lingkungan pengembang dan CI yang terpapar.
- **Koreksi:** Pantau rilis Pillow, perbarui, lalu hapus `--ignore-vuln`.
- **Kriteria penerimaan:** Audit dev lulus tanpa pengecualian.

#### AUD-19 — Installer dan DMG belum reprodusibel byte demi byte
- **Masalah:** Build .NET dan bundel engine identik antar-build, tetapi installer dan DMG berbeda.
- **Bukti:** `docs/release/package-verification.md`; checklist butir 4 ❌.
- **Modul:** Distribusi.
- **Dampak:** Pihak ketiga tidak dapat memverifikasi paket akhir dengan membangun ulang. Atestasi Sigstore tetap memberi jejak asal.
- **Koreksi:** Normalisasi stempel waktu dan urutan di Inno Setup dan pembuatan DMG, atau dokumentasikan verifikasi isi yang dapat direproduksi sebagai pengganti.
- **Kriteria penerimaan:** Dua build dari commit yang sama menghasilkan checksum installer dan DMG yang sama, atau prosedur verifikasi isi terdokumentasi dan diuji.

### Enhancement

| ID | Usulan | Modul | Kriteria penerimaan |
|---|---|---|---|
| AUD-20 | Ekspor temuan ke SARIF 2.1.0 | Desktop, laporan | Berkas lulus validasi skema SARIF; impor ulang ke CyberNalar menghasilkan temuan yang sama |
| AUD-21 | Naikkan Burp Suite dan Nessus ke L3 dengan laporan yang dihasilkan sendiri dari aplikasi uji | Engine importer | Fixture dari pemindaian sendiri; semua bidang yang dipakai teruji |
| AUD-22 | Dukungan Mac Intel (revisi ADR-0008) | Distribusi | Paket `osx-x64` lulus uji pasang di `macos-15-intel` |
| AUD-23 | Model klasifikasi lokal dengan penjelasan SHAP/LIME (pelengkap XAI-VD) | Engine AI, Desktop | Model terlatih dengan metrik pada data uji terpisah; penjelasan tampil per temuan; teks "belum tersedia" dihapus hanya setelah itu |

## 6. Kriteria penerimaan untuk label siap produksi

CyberNalar dapat dinyatakan siap produksi bila semua butir berikut terverifikasi dan tercatat:

1. AUD-01: paket bertanda tangan dan dinotarisasi.
2. AUD-02: uji manual di setiap OS yang diklaim, dan klaim platform hanya untuk OS yang diuji.
3. AUD-03: uji usabilitas dengan peserta, dengan hasil di laporan usabilitas.
4. AUD-04: tidak ada klaim fitur yang tidak ada di antarmuka, situs, atau dokumen.
5. AUD-07: keputusan dan implementasi perlindungan data saat disimpan.
6. AUD-11: rilis dari branch utama yang diproteksi.
7. Semua uji CI hijau di commit rilis, dan matriks keterlacakan diperbarui (AUD-08).

AUD-05 dan AUD-06 adalah syarat untuk **klaim riset**, bukan untuk kelayakan aplikasi. Keduanya harus ditangani sebelum Bab IV tesis dan artikel jurnal menyatakan manfaat RAG atau prioritas kontekstual.

Audit independen oleh pemeriksa manusia yang tidak terlibat dalam pembangunan disarankan sebelum label siap produksi diberikan (lihat §1).
