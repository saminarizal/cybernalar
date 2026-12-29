# Changelog

Format mengikuti [Keep a Changelog](https://keepachangelog.com/id/1.1.0/), versi mengikuti [SemVer 2.0](https://semver.org/lang/id/).
Versi produk ditulis di `Directory.Build.props`; proses rilis di [docs/release](docs/release/README.md).

## [Unreleased]
Branch `feat/auto-scan` (belum dirilis). Rancangan: [docs/19](docs/19-pemindaian-otomatis.md), [ADR-0025](docs/adr/0025-pemindaian-otomatis-dengan-alat-resmi.md).

### Ditambahkan
- Pemindaian otomatis di layar Import: Opengrep, Gitleaks, Trivy, OSV-Scanner untuk folder kode; ZAP (pasif) dan Nuclei (non-intrusif) untuk URL. Alat resmi diunduh pada pemakaian pertama, ukuran dan SHA-256 diperiksa terhadap manifest yang dipatok, lalu keluarannya diimpor otomatis.
- Izin jaringan per proyek (unduhan alat dan data alat, kontak ke host target, kueri OSV), semuanya mati secara bawaan dan diaudit.
- Setelah pemindaian: peringkat TOPSIS dan analisis AI opsional untuk 10 temuan teratas (hipotesis untuk ditinjau).
- Workflow `scanner-tools`: manifest dari checksum resmi dan tanda tangan cosign, uji asap unduh-pindai-impor di Windows, macOS, dan Linux.
- Aktifkan kembali proyek (unarchive): proyek terarsip dapat dibuka lagi dari halaman proyek dan menerima pekerjaan baru; dicatat sebagai `project.reactivated` di audit.
- Hapus proyek permanen: membuang satu proyek beserta seluruh asesmen, temuan, impor, pemindaian, aset, cakupan, otorisasi, remediasi, dan laporannya dalam satu transaksi purge; berkas impor yang tidak lagi dirujuk dan folder keluaran pemindaian ikut dihapus; dicatat sebagai `project.deleted` (jejak audit tetap ada). Berfungsi walau proyek diarsipkan.

### Diubah
- Kontrak IPC 1.4 (aditif): job `tools.install` dan `scan.run`, status alat terkelola di `/v1/tools`. Engine 0.5.0.
- Migrasi `0006_automated_scans`: tabel `project_scan_settings` dan `scan_runs`.
- ADR-0002 (hanya impor) digantikan sebagian oleh ADR-0025.
- Proyek terarsip tidak lagi menghalangi penghapusan asesmen: pembersihan temuan tetap diizinkan walau proyek diarsipkan (penghalang integritas data lain tetap berlaku).

## [0.2.0] - 2026-12-24
Rilis kedua: importer untuk 17 alat baru dan perbaikan 11 dari 12 cacat QA (semua Mayor); lihat [catatan rilis](docs/release/notes/v0.2.0.md) ([English](docs/release/notes/en/v0.2.0.md)). Rencana dan status importer: [docs/18](docs/18-rencana-importer-0.2.0.md).

### Ditambahkan
- Importer baru: Gitleaks, Grype, pip-audit, npm audit (v2), KICS, Hadolint, ModelScan, ModelAudit, Nuclei (JSON Lines), promptfoo (hasil eval), garak (hitlog), CycloneDX 1.4–1.7 (SBOM/VDR/VEX), OWASP Dependency-Check, Burp Suite XML, Nessus `.nessus`, OpenVAS XML. SARIF dari Checkov, KICS, Hadolint, Gitleaks, CodeQL, dan Dependency-Check diuji dengan fixture nyata. OpenVAS juga diuji dengan pemindaian sungguhan di CI.
- Pemuat laporan JSON Lines (batas per baris) dan XML aman (entitas, referensi eksternal, dan DTD eksternal ditolak).
- Aplikasi uji `tests/sample-apps/vulnlab-portal` (sengaja rentan, hanya untuk fixture CI di 127.0.0.1) dan workflow pembuat fixture untuk alat 0.2.0.
- `scripts/sync_formats.py --check`: daftar format di registri engine, skema kontrak, migrasi, katalog .NET, dan katalog alat diperiksa di CI.

### Diubah
- Kontrak IPC 1.3 (aditif): format impor baru dan kategori alat `ai_ml`; format baru hanya dapat dipaksa dengan kontrak 1.3.
- Migrasi basis data `0005_import_formats_0_2`: `assessment_sources.detected_format` menerima format baru.
- Satu katalog format di aplikasi desktop (`ImportFormats`) untuk validasi impor, label, dan pilihan format di layar Import.
- Engine 0.4.0. Tingkat dukungan L0–L3 dijelaskan di docs/04 §2 dan sebagai tooltip label tingkat di layar Import.
- `THIRD-PARTY-NOTICES.txt` memuat teks lisensi lengkap setiap komponen (teks standar SPDX untuk paket NuGet yang hanya menyatakan ID); komponen tanpa teks menggagalkan build rilis.

### Diperbaiki
- DEF-QA-02: bukti yang verifikasi hash terakhirnya gagal ditolak sebagai dasar keputusan; tidak dipakai lagi saat item remediasi dibuka kembali.
- DEF-QA-04: status remediasi tampil sebagai label, bukan kode basis data.
- DEF-QA-05: kolom Score dan detail temuan memakai peringkat prioritas terakhir (skor, peringkat, metode).
- DEF-QA-06: kembali dari pratinjau laporan mempertahankan proyek, laporan, dan pengaturan.
- DEF-QA-07: analisis sensitivitas hampir linear (merge sort untuk pasangan Kendall dan rank reversal); hasil identik.
- DEF-QA-12: audit dependensi engine di CI dari ekspor `uv.lock`; kerentanan runtime menggagalkan build.
- DEF-QA-01: kegagalan koneksi model, HTTP 429, dan 5xx dapat dicoba ulang.
- DEF-QA-08: tooltip Export SARIF yang jujur; daftar alat di layar Temuan tidak lagi basi.
- DEF-QA-09: nama aksesibel untuk catatan tinjauan Analis AI dan sakelar editor asesmen.
- DEF-QA-10: basis data rusak tidak terkunci di Windows setelah gagal dibuka.
- DEF-QA-11: "Fix verified" untuk temuan dengan item remediasi terbuka hanya lewat verifikasi item itu.

### Keamanan
- Nilai sensitif di snippet IaC (password, token, api_key, env Kubernetes) disamarkan saat impor; Checkov menaruh seluruh manifest, termasuk nilai env, di snippet.
- Header cookie dan otorisasi disamarkan di laporan Nuclei dan Burp; nilai rahasia yang dijaga asersi promptfoo disamarkan.

### Catatan
- Burp dan Nessus diuji dengan contoh ekspor publik DefectDojo (BSD-3-Clause), bukan pemindaian sendiri; dukungan L2. OpenVAS L3: juga diuji dengan pemindaian sendiri di CI terhadap vulnlab-portal (19 hasil).
- PyRIT tidak didukung: PyRIT 1.2.1 tidak punya ekspor berkas.
- DEF-QA-13 (Pillow, hanya grup dev) belum punya versi perbaikan; audit CI mengabaikan ID itu saja.
- Belum ditandatangani kode, belum diuji manual di perangkat pengguna, belum ada uji usabilitas dengan peserta.

## [0.1.0-rc.2] - 2026-12-23
Kandidat rilis kedua, pra-rilis. Fitur dan cacat yang diketahui sama dengan rc.1; lihat [catatan rilis](docs/release/notes/v0.1.0-rc.2.md) ([English](docs/release/notes/en/v0.1.0-rc.2.md)).

### Diubah
- Antarmuka aplikasi desktop, dialog, pesan validasi dan galat, serta isi laporan PDF, DOCX, JSON, dan CSV berbahasa Inggris; format tanggal dan angka en-US.
- Header CSV laporan berbahasa Inggris (`key`, `title`, `group`, `validation_status`, ...). Skrip yang membaca CSV rc.1 perlu disesuaikan.
- Pesan engine untuk pengguna (galat impor, kemampuan, kriteria prioritas) berbahasa Inggris. Templat prompt AI, penanda penyamaran untuk model, dan isi basis pengetahuan tidak diubah.
- Judul temuan dependensi baru berbentuk "… in paket versi".
- Logo horizontal berlatar transparan; bentuk, tipografi, dan warna tidak berubah.
- DMG macOS memuat panduan instalasi bahasa Inggris dan Indonesia; catatan rilis GitHub dwibahasa.
- Website resmi dwibahasa: Indonesia di akar, Inggris di `/en/`, dengan pengalih bahasa.

## [0.1.0-rc.1] - 2026-12-23
Kandidat rilis pertama, pra-rilis. QA memutuskan belum siap untuk produksi; lihat [catatan rilis](docs/release/notes/v0.1.0-rc.1.md).

### Ditambahkan
- Aplikasi desktop Avalonia / .NET 10: workspace SQLite lokal, log audit berantai hash, cadangan terenkripsi opsional dan pemulihan, proyek, otorisasi, aset, cakupan, pencarian global, preferensi, tema terang dan gelap.
- Engine lokal Python 3.12 (loopback dan token sesi): importer SARIF 2.1.0, Semgrep, Bandit, Trivy, OSV-Scanner, ZAP; normalisasi, sidik jari, dan korelasi; penyamaran rahasia saat impor.
- Validasi manusia dengan alasan wajib; bukti dengan hash SHA-256.
- AI Intelligence Engine: analisis terstruktur dari Ollama lokal (penyedia jarak jauh hanya dengan persetujuan per proyek), basis pengetahuan RAG, prioritas `prio-v1` dan kandidat TOPSIS dengan analisis sensitivitas, kerangka eksperimen A sampai D.
- Remediasi 6 status dengan verifikasi berbukti dan persetujuan; laporan berversi dari isi beku dengan ekspor PDF, DOCX, JSON, CSV; ikhtisar dari basis data.
- Dokumentasi dan uji QA: skenario gagal, keamanan, aksesibilitas, luring, performa, evaluasi heuristik, register cacat.
- Distribusi: installer Windows per pengguna, DMG macOS Apple Silicon dengan engine Python terbundel, `SHA256SUMS.txt`, SBOM CycloneDX, `THIRD-PARTY-NOTICES.txt`, atestasi provenance build, uji instal/jalan/uninstal otomatis, cek reprodusibilitas.
- Opsi `--check-engine`; laporan crash lokal yang menyamarkan path.
- Website resmi (`website/`).

### Diketahui
- Cacat terbuka DEF-QA-01, 02, 04 sampai 13 (`docs/qa/defect-register.md`), 6 di antaranya Mayor.
- Paket tidak ditandatangani dengan Authenticode/Developer ID dan tidak dinotarisasi.

[Belum dirilis]: https://github.com/saminarizal/cybernalar/compare/v0.1.0-rc.2...HEAD
[0.1.0-rc.2]: https://github.com/saminarizal/cybernalar/releases/tag/v0.1.0-rc.2
[0.1.0-rc.1]: https://github.com/saminarizal/cybernalar/releases/tag/v0.1.0-rc.1
