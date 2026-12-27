# ADR-0025 — Pemindaian otomatis dengan alat resmi yang diunduh dan diverifikasi

- **Status:** Accepted (2026-12-27, keputusan pengguna). Menggantikan sebagian ADR-0002.
- **Konteks:** Sampai 0.2.0 CyberNalar hanya membaca berkas hasil alat (ADR-0002). Uji manual pengguna menunjukkan alur itu berat: memasang Docker, menjalankan perintah di terminal, lalu mengimpor berkas satu per satu. Pengguna meminta agar CyberNalar menjalankan alat sendiri dan langsung menghasilkan analisis, dengan empat pilihan (2026-12-27): alat diunduh otomatis; cakupan kode dan dependensi, situs web pasif, serta server dan infrastruktur; TOPSIS untuk semua temuan dan AI untuk temuan teratas; izin jaringan per proyek.

## Keputusan

1. **Alat tetap milik pihak ketiga.** CyberNalar tidak membundel biner pemindai. Pada pemakaian pertama engine mengunduh rilis resmi dari alamat di manifest yang dipatok (`engines/security/app/tools/manifest.json`), memeriksa SHA-256 dan ukuran, mengekstrak dengan aman ke folder data aplikasi, dan mencatat versinya. Hash di manifest diambil dari berkas checksum resmi pemilik alat (Trivy, Gitleaks, Nuclei, OSV-Scanner, Temurin) atau `ZapVersions.xml` (ZAP); untuk Opengrep, yang hanya menerbitkan tanda tangan cosign, hash dihitung setelah tanda tangan diverifikasi di CI. Berkas yang hash-nya tidak cocok dibuang dan tidak pernah dijalankan.
2. **Tiga jenis pemindaian:**
   - *Kode dan dependensi* (folder lokal): Opengrep (SAST), Gitleaks (rahasia, selalu `--redact`), Trivy `fs` (kerentanan paket dan miskonfigurasi), OSV-Scanner (dependensi).
   - *Situs web pasif* (URL): ZAP (spider + pemindaian pasif saja; tanpa active scan) dan Nuclei (tanpa template bertag `intrusive`, `dos`, `fuzz`, `bruteforce`; tanpa interactsh; batas laju).
   - *Server dan infrastruktur*: OpenVAS hanya lewat kontainer komunitas Greenbone di Docker; satu-satunya bagian yang mewajibkan Docker.
3. **Gerbang sebelum setiap pemindaian** (diperiksa .NET lalu diperiksa ulang engine): asesmen aktif, otorisasi aktif yang mengizinkan jenis asesmen, aturan cakupan *include* yang terkait asesmen dan cocok dengan target, dan untuk target jaringan izin jaringan proyek yang dinyalakan pengguna. Engine menolak target yang host-nya tidak ada di daftar host yang diizinkan.
4. **Jaringan:** luring tetap bawaan. Tiga jenis lalu lintas keluar dibedakan dan masing-masing butuh persetujuan tersendiri: (a) unduhan alat dan data alat (rilis GitHub, basis data Trivy, template Nuclei); (b) kueri OSV-Scanner ke `api.osv.dev` yang mengirim nama dan versi paket; (c) lalu lintas ke target DAST. Setiap proses alat dicatat (alat, versi, SHA-256, target, waktu, kode keluar) di `scan_runs` dan `audit_logs`.
5. **Hasil masuk lewat jalur impor yang sama** (ADR-0019): berkas keluaran alat ditulis ke workspace lalu diimpor oleh `ImportService`, sehingga normalisasi, duplikat, riwayat, dan pemisahan "dilaporkan alat" vs "divalidasi manusia" tidak berubah.
6. **Analisis otomatis:** setelah impor, TOPSIS/prio-v1 dihitung untuk semua temuan; analisis AI berbasis bukti (ADR-0021) hanya untuk N temuan teratas (bawaan 10, maksimum 20) dan hanya bila model dikonfigurasi. Keluaran AI tetap hipotesis yang menunggu tinjauan manusia.
7. **Tidak dilakukan:** active scan, fuzzing, uji kredensial, eksploitasi, pemindaian jaringan di luar host yang diizinkan, dan penyimpanan nilai rahasia yang ditemukan.

## Konsekuensi

- (+) Pengguna cukup memilih aset dan menekan *Run scan*; hasilnya sudah berupa temuan yang diprioritaskan.
- (+) Rantai pasok lebih terkendali daripada pengguna mengunduh sendiri: versi dipatok, hash diperiksa, sumber hanya rilis resmi.
- (−) Unduhan pertama besar (ZAP + JRE sekitar 300 MB) dan butuh internet; pembaruan alat butuh rilis CyberNalar baru (manifest baru).
- (−) Permukaan risiko bertambah: CyberNalar kini memulai proses pihak ketiga dan lalu lintas jaringan ke target. Mitigasinya gerbang di butir 3, proses tanpa shell, lingkungan proses yang dibersihkan, batas waktu, dan tombol berhenti.
- (−) Opengrep-rules berlisensi LGPL-2.1 dengan Commons Clause (tidak boleh dijual); aturan diunduh pengguna dari sumbernya dan tidak didistribusikan ulang oleh CyberNalar.
- (−) Kebenaran klaim kompatibilitas tiap alat di Windows dan macOS hanya sejauh yang diuji di CI (runner `windows-2025` dan `macos-15`).
