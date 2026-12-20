# ADR-0019 — Mesin asesmen berbasis adaptor impor, model temuan ternormalisasi, dan status validasi

- Status: Accepted (2026-12-20)
- Melanjutkan: ADR-0002 (hanya impor), ADR-0003 (SARIF kanonik), ADR-0004 (verifikasi vs hipotesis), ADR-0012 (penulis tunggal), ADR-0016 (kontrak IPC v1)

## Konteks

Permintaan: mesin asesmen keamanan dengan arsitektur adaptor yang modular untuk Semgrep, Bandit, OWASP ZAP, Trivy,
dan OSV-Scanner; impor dan normalisasi laporan diprioritaskan sebelum orkestrasi; eksekusi dibatasi ke cakupan
berizin dan lingkungan uji terkendali; tanpa pengujian destruktif, target tak berizin, serangan kredensial, atau
otomasi eksploitasi; status validasi Unreviewed s.d. Accepted Risk dengan justifikasi dan audit.

## Keputusan

1. **Adaptor di engine Python** (`engines/security/app/importers`). Setiap adaptor mengimplementasikan
   `detect(document, filename) → keyakinan` dan `parse(document, ctx) → ParsedReport`. Registri memilih adaptor
   dari struktur dokumen, bukan ekstensi berkas. Adaptor baru = satu modul + fixture nyata + entri registri.
2. **Tidak ada orkestrasi**. Engine menyediakan `/v1/tools` yang hanya membaca ketersediaan alat. Menjalankan
   pemindai dari aplikasi memerlukan ADR baru dan persetujuan eksplisit pengguna.
3. **Kontrak IPC 1.1** (aditif): format `semgrep-json`/`bandit-json`, field normalisasi pada `rawResult` dan
   `candidateFinding`, `path_bases`, `/v1/workspace`, `/v1/tools`, kode problem tambahan. Engine melayani 1.0 dan 1.1.
4. **Normalisasi dan korelasi di engine; keputusan cakupan dan deduplikasi lintas impor di .NET**. Engine tidak
   menyimpan apa pun secara permanen. .NET mencakup fingerprint ke aset (`sha256(fp | asset_id)`), menerapkan
   aturan cakupan per hasil, dan menggabungkan dengan temuan yang sudah ada dalam satu transaksi.
5. **Impor dibatasi otorisasi dan cakupan**: tanpa otorisasi aktif yang mengizinkan domain asesmen dan tanpa aturan
   cakupan *termasuk* yang berlaku, impor ditolak. Hasil di luar cakupan disimpan sebagai hasil mentah berstatus
   karantina/dikecualikan dan tidak menjadi temuan.
6. **Status validasi** ditambah `under_review` dan `duplicate` (dengan `duplicate_of_finding_id`); justifikasi
   minimum 20 karakter untuk keputusan penting; `risk_accepted` mewajibkan pemberi keputusan dan tanggal tinjau;
   keputusan append-only dan diaudit. Hasil alat tidak pernah menulis status validasi.
7. **Migrasi 0002** membangun ulang tabel yang CHECK-nya berubah dengan prosedur 12 langkah SQLite. MigrationRunner
   mendukung direktif `-- cybernalar:foreign_keys=off` dan menjalankan `foreign_key_check` sebelum commit.
8. **Fixture nyata**: setiap adaptor diuji dengan keluaran alat sungguhan terhadap `tests/sample-apps/vuln-python`
   (proyek uji yang sengaja rentan). ZAP hanya passive scan ke `127.0.0.1`.

## Konsekuensi

- Menambah alat cukup menambah adaptor dan fixture; .NET tidak berubah selama kontrak 1.x terpenuhi.
- Impor memerlukan engine lokal yang berjalan; tanpa engine, impor gagal dengan pesan yang jelas.
- Fingerprint kode berbasis baris sensitif terhadap pergeseran kode (lihat docs/14 §6).
- Data yang sudah ada dimigrasikan tanpa kehilangan; keputusan `risk_accepted` lama diberi pemberi keputusan
  "(tidak tercatat sebelum migrasi 0002)" alih-alih nilai karangan.
