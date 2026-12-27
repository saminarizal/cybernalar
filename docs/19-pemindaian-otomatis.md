# 19 — Pemindaian otomatis (branch 0.3.0)

Status: dalam pengembangan di branch `feat/auto-scan`, belum dirilis. Keputusan: [ADR-0025](adr/0025-pemindaian-otomatis-dengan-alat-resmi.md). Kontrak IPC 1.4, migrasi `0006_automated_scans`.

## 1. Alur pengguna

1. Buka asesmen, pilih **Import**, pilih aset.
2. Kartu **Automatic scan** muncul bila aset dapat dipindai: folder kode (Source repository, Dependency manifest, Configuration) atau URL (Web application, API).
3. Nyalakan izin jaringan proyek yang perlu (bagian 4), centang alat, tekan **Run scan**.
4. Engine mengunduh alat yang belum ada, memeriksa SHA-256, menjalankan alat satu per satu, lalu keluarannya diimpor lewat jalur impor biasa (normalisasi, duplikat, karantina di luar cakupan).
5. Bila ada temuan baru atau gabungan: peringkat TOPSIS untuk semua temuan proyek, lalu (opsional) analisis AI untuk 10 temuan teratas bila model AI sudah dikonfigurasi. Hasil AI tetap hipotesis yang menunggu tinjauan.

Impor berkas manual tetap tersedia di halaman yang sama.

## 2. Alat dan versi yang dipatok

Versi dipatok 2026-12-27 dari tag stabil terbaru (`git ls-remote --tags`). Hash dan ukuran ada di `engines/security/app/tools/manifest.json`, dibuat oleh workflow `scanner-tools` (`tools/scanners/build_manifest.py`).

| Alat | Versi | Lisensi | Sumber hash | Jaringan saat berjalan |
|---|---|---|---|---|
| Opengrep | 2.2.0 | LGPL-2.1 | cosign `verify-blob` (sertifikat GitHub Actions opengrep/opengrep), SHA-256 dihitung | tidak |
| Opengrep Rules | commit `f1d2b562b414` | LGPL-2.1 + Commons Clause | SHA-256 arsip commit dihitung | tidak |
| Gitleaks | 8.30.1 | MIT | `gitleaks_8.30.1_checksums.txt` | tidak |
| Trivy | 0.77.0 | Apache-2.0 | `trivy_0.77.0_checksums.txt` | basis data kerentanan (mirror.gcr.io / ghcr.io) |
| OSV-Scanner | 2.8.1 | Apache-2.0 | `osv-scanner_SHA256SUMS` | `api.osv.dev` (nama dan versi paket) |
| ZAP | 2.17.1 (paket Java) | Apache-2.0 | `ZapVersions.xml` resmi | hanya host target |
| Eclipse Temurin JRE | 21.0.13+9 | GPL-2.0 + Classpath Exception | `<berkas>.sha256.txt` resmi | tidak |
| Nuclei | 3.11.1 | MIT | `nuclei_3.11.1_checksums.txt` | hanya host target |
| Nuclei Templates | v10.5.5 | MIT | SHA-256 arsip tag dihitung | tidak |

Platform: `windows-x64`, `macos-arm64`, `macos-x64`, `linux-x64`. Semgrep CE tidak dipakai karena dukungan Windows bawaannya belum dapat dipastikan; Opengrep menerbitkan biner Windows. Bandit tidak dijalankan otomatis karena Python yang dibundel tidak memuat pip; aturan Python Opengrep menutup sebagian besar pola Bandit, dan laporan Bandit tetap dapat diimpor.

## 3. Perintah yang dijalankan

Semua argumen berupa daftar (tanpa shell); lingkungan proses dibersihkan dan `HOME` dipisah per alat.

| Alat | Inti perintah |
|---|---|
| Opengrep | `opengrep scan --json-output <out> --disable-version-check --timeout 30 --max-target-bytes 2000000 --config <rules>/<bahasa>… <folder>` |
| Gitleaks | `gitleaks dir <folder> --report-format json --report-path <out> --redact --no-banner --exit-code 0` |
| Trivy | `trivy fs --scanners vuln,misconfig --format json --output <out> --cache-dir <data>/trivy-cache --disable-telemetry <folder>` (tanpa izin data: `--skip-db-update --offline-scan`) |
| OSV-Scanner | `osv-scanner scan source --recursive --format json --output-file <out> <folder>` |
| ZAP | `java -jar zap.jar -cmd -silent -autorun <plan>`; rencana: `passiveScan-config`, `spider` (konteks hanya host yang diizinkan), `passiveScan-wait`, `report traditional-json`. Tanpa `activeScan`. |
| Nuclei | `nuclei -u <url> -t <templates> -type http -etags intrusive,dos,fuzz,…,takeover -ni -duc -rl 5 -c 2 -timeout 10 -retries 0 -jsonl -o <out>` |

## 4. Gerbang dan izin

- **.NET** (`ScanService.PlanAsync`): gerbang yang sama dengan impor (asesmen aktif, otorisasi aktif, aturan *include* untuk aset). Untuk URL: host dan URL target harus cocok dengan aturan *include* (Host atau URL prefix) dan tidak cocok dengan aturan *exclude*; daftar host yang diizinkan hanya host target itu.
- **Engine** (`check_target`, `check_network`): menolak skema selain http(s), URL berkredensial, host di luar `allowed_hosts`, target web tanpa izin jaringan, OSV-Scanner tanpa izin `osv_api`, dan Trivy tanpa izin data bila basis datanya belum ada.
- **Izin proyek** (`project_scan_settings`, semua mati secara bawaan, perubahan diaudit): unduhan alat dan data alat; kontak ke host target; kueri OSV.

## 5. Catatan dan jejak

`scan_runs` mencatat alat, versi, SHA-256 rilis, target, host yang boleh dihubungi, status, kode keluar, lama proses, dan sumber impor hasilnya. `audit_logs` mendapat `scan.settings_changed`, `scan.started`, `scan.finished`. Berkas keluaran alat disimpan di `workspace/scans/<id>/` beserta log stdout/stderr, lalu disalin berbasis hash seperti impor biasa.

## 6. Bukti uji

- Engine: `tests/test_scan_tools.py` (hash tidak cocok, unduhan melebihi ukuran, zip/tar traversal, symlink keluar arsip, host unduhan di luar daftar, gerbang target, izin, rencana ZAP pasif, argumen Nuclei, Gitleaks `--redact`, proses palsu dan pengumpulan laporan).
- .NET: `tests/CyberNalar.Tests/Infrastructure/ScanServiceTests.cs` (gerbang host, URL tidak sah, izin jaringan, izin unduhan, audit pengaturan, impor rekaman Trivy nyata, kegagalan engine tercatat).
- Uji asap CI `scanner-tools` di tiga OS: unduh dan verifikasi semua alat, pindai `tests/sample-apps/vulnlab-portal` (folder) dan portal yang sama di `127.0.0.1:5000`, lalu impor. Run 52124082595 (commit 148f8cf), sama di `windows-2025`, `macos-15`, dan `ubuntu-latest` kecuali jumlah ZAP:

| Alat | Hasil mentah | Kandidat temuan | Lama (detik, Windows / macOS / Ubuntu) |
|---|---|---|---|
| Opengrep | 46 | 40 | 3,5 / 2,2 / 2,5 |
| Gitleaks | 2 | 2 | 1,0 / 0,6 / 0,5 |
| Trivy | 86 | 86 | 11,5 / 12,5 / 8,5 |
| OSV-Scanner | 110 | 42 | 3,0 / 2,8 / 2,5 |
| ZAP (pasif) | 26 / 28 / 28 | 10 | 19,0 / 18,7 / 14,0 |

  Nuclei: dengan template semua tingkat (run 52122115554) menghasilkan 18 hasil, semuanya tingkat info, dalam sekitar 792 detik pada 10 permintaan per detik; tanpa template info (run 52124082595) 0 hasil dalam sekitar 520 detik. Template info dipakai lagi karena memberi hasil; konsekuensinya Nuclei adalah alat paling lambat (bawaan aplikasi 5 permintaan per detik, jadi lebih lama lagi pada target sungguhan).

## 7. Belum dikerjakan

- **OpenVAS lewat Docker** (server dan infrastruktur). Membutuhkan tumpukan kontainer komunitas Greenbone dan sinkronisasi feed yang dapat memakan waktu lama; belum dibangun di branch ini. Laporan OpenVAS XML tetap dapat diimpor.
- Pembaruan alat butuh manifest baru (rilis CyberNalar baru); tidak ada pembaruan otomatis di luar manifest.
- Uji di Windows 10/11 dan macOS desktop sungguhan belum dilakukan; bukti hanya dari runner CI `windows-2025` dan `macos-15`.
- Analisis AI dijalankan pada 10 temuan teratas proyek (bukan hanya asesmen yang baru dipindai).
