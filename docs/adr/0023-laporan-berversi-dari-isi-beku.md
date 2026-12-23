# ADR-0023 — Laporan berversi dari isi beku; PDF lewat SkiaSharp, DOCX lewat Open XML SDK

- **Status:** Accepted (2026-12-23). Menuntaskan bagian laporan ADR-0018 (pemilihan pustaka PDF yang sebelumnya terbuka).
- **Konteks:** Laporan asesmen dipakai pemilik aset dan penguji tesis. Laporan harus dapat ditelusuri ke data saat dibuat, memisahkan temuan tervalidasi manusia dari hasil alat yang belum diverifikasi dan dari hipotesis AI, serta tidak membocorkan rahasia atau path lokal. Format yang diminta: PDF, DOCX, JSON, CSV.

## Keputusan

1. **Isi beku.** `ReportBuilder` (Application, kode murni) menyusun `ReportDocument` dari `ReportSourceData` yang dibaca dalam satu transaksi baca. Menyimpan versi menulis `report_versions.content_json` + `content_sha256` + `report_version_items` (kelompok `validated`/`rejected`/`unverified`, keputusan dan analisis AI yang dipakai). Versi bersifat append-only (trigger). Pratinjau tanpa menyimpan memakai builder yang sama tetapi tidak menulis apa pun.
2. **Semua format dari isi beku.** Renderer (`IReportRenderer`, Infrastructure) hanya membaca `ReportDocument` dari versi yang hash-nya diperiksa ulang saat dibaca; ekspor dicatat di `report_exports` (format, path relatif workspace, SHA-256 berkas, ukuran, ringkasan penyamaran, pengguna, waktu). Berkas tidak pernah ditimpa.
3. **Pemisahan isi.** Tiga kelompok temuan ditampilkan di subbagian terpisah dengan label: *Tervalidasi manusia* (Terkonfirmasi, Risiko diterima, Perbaikan terverifikasi), *Belum diverifikasi* (hasil alat; selalu ber-callout "Belum diverifikasi manusia"), *Ditolak analis* (opsional). Hipotesis AI selalu di callout "AI · hipotesis, bukan bukti" dengan model, lokasi pemrosesan, versi prompt, snapshot basis pengetahuan, dan putusan tinjauan manusia. Bagian sampul, pengungkapan AI, dan keterbatasan wajib.
4. **Penyamaran saat penyusunan** (`ReportRedactor`, Domain): blok PEM, nilai rahasia pada penugasan (`password=`, `api_key:` …), kredensial di URL, `Password=` di connection string, token berpola (AWS `AKIA…`, GitHub `gh*_`/`github_pat_`, `sk-…`, Slack `xox…`, Google `AIza…`, JWT, Bearer) diganti `***`; root workspace dan direktori home diganti `[lokal]`; email (default aktif) dan host/IP internal (opsional) disamarkan. Potongan bukti dibatasi baris/karakter; bukti bertanda sensitif tidak pernah dipotong ke laporan; lampiran tidak disalin, hanya hash-nya.
5. **Pustaka.** PDF: **SkiaSharp** `SKDocument.CreatePdf` (MIT; sudah menjadi dependensi transitif Avalonia.Skia) dengan tata letak sendiri (dua lintasan untuk "Halaman x dari y"), font Inter/JetBrains Mono (OFL) dan logo resmi tertanam sebagai resource. DOCX: **DocumentFormat.OpenXml** (MIT). JSON: `System.Text.Json`. CSV: RFC 4180, UTF-8 BOM, sel yang diawali `= + - @ \t \r` diberi awalan `'` untuk mencegah injeksi formula. Uji membaca hasil kembali dengan **PdfPig** (Apache-2.0) dan Open XML SDK.

## Alternatif yang ditolak

- **PDFsharp/MigraDoc 6.5+**: berlisensi AGPL-3.0 (versi ≤ 6.2 MIT), tidak cocok dengan lisensi Apache-2.0 repo tanpa mengubah lisensi produk.
- **QuestPDF**: Community License v3.0 (berlaku 6 Juli 2026) adalah lisensi *source-available*, bukan lisensi OSI; gratis bersyarat (antara lain pendapatan tahunan di bawah USD 1 juta; instansi pemerintah tidak memenuhi syarat). Pengguna turunan CyberNalar (mis. instansi) dapat terkena syarat itu.
- **HTML → PDF lewat browser headless**: menambah Chromium dan permukaan serangan; bertentangan dengan dependensi minimal.
- **SARIF/HTML** (ada di frame Figma 20): tidak termasuk format yang diminta pada tahap ini; SARIF tetap format impor kanonik (ADR-0003).

## Konsekuensi

- (+) Setiap berkas ekspor dapat ditelusuri ke hash isi versi dan keputusan manusia yang dipakai; format berbeda selalu berisi data yang sama.
- (+) Tidak ada data yang keluar dari perangkat; semua renderer lokal.
- (−) Tata letak PDF ditulis sendiri: tidak ada hyphenation, tabel dengan sel sangat panjang dipotong per baris kata; tidak ada daftar isi bertautan.
- (−) DOCX memakai Calibri/Consolas sebagai nama font (tidak disematkan); tampilan bergantung font di komputer pembaca.
- (−) Penyamaran berbasis pola: dapat meleset (positif/negatif palsu). Analis tetap wajib memeriksa pratinjau sebelum berbagi.
