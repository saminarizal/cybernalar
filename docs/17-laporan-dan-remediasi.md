# 17 — Laporan, remediasi, dan ikhtisar

> Status: Implementasi awal (2026-12-23, branch `feat/reporting`, migrasi `0004_reporting_remediation`). Keputusan: [ADR-0023](adr/0023-laporan-berversi-dari-isi-beku.md), [ADR-0024](adr/0024-alur-remediasi-dengan-verifikasi-dan-persetujuan.md). Desain: frame Figma 05 (Ikhtisar), 18 (Remediasi), 19 (Penyusun laporan), 20 (Pratinjau laporan).

## 1. Penyusun laporan

Isi laporan (17 bagian, urutan tetap; nomor tampil mengikuti bagian yang dipilih):

| # | Bagian | Sumber data |
|---|---|---|
| 01 | Sampul (logo resmi, klasifikasi, versi, hash isi) | `reports`, `report_versions` |
| 02 | Ringkasan eksekutif | jumlah per kelompok dan severity, remediasi; catatan analis |
| 03 | Tujuan asesmen | teks analis, atau tujuan proyek dan tujuan tiap asesmen |
| 04 | Cakupan yang diotorisasi | `authorizations`, `assets`, `assessment_scopes` |
| 05 | Metodologi | asesmen, alur impor → validasi manusia → AI → prioritas → remediasi |
| 06 | Alat dan versi model AI | `assessment_sources` (alat, versi, parser, engine), model AI yang dipakai |
| 07 | Ringkasan temuan | tabel per kelompok |
| 08 | Distribusi severity | severity × kelompok |
| 09 | Rincian temuan | per kelompok: tervalidasi manusia / belum diverifikasi / ditolak analis |
| 10 | Bukti pendukung | ringkasan, hash, potongan isi tersamarkan (opsional) |
| 11 | Pengungkapan analisis AI | model, lokasi pemrosesan, data keluar perangkat, prompt, snapshot KB, tinjauan |
| 12 | Keputusan validasi manusia | `validation_decisions` (status, alasan, analis, waktu, lihat AI atau tidak) |
| 13 | Prioritas risiko | peringkat terakhir (`priority_rankings`), metode, bobot, sensitivitas |
| 14 | Rekomendasi remediasi | item remediasi + langkah AI yang berstatus hipotesis |
| 15 | Keterbatasan asesmen | daftar tetap + catatan analis |
| 16 | Kesimpulan | teks analis, atau ringkasan otomatis berbasis jumlah |
| 17 | Referensi | CWE dan rujukan basis pengetahuan yang dikutip |

Templat: *Laporan teknis lengkap* (semua bagian), *Ringkasan eksekutif*, *Laporan remediasi*, *Lampiran riset*. Sampul, pengungkapan AI, dan keterbatasan wajib di semua templat.

Kustomisasi: judul, organisasi, penyusun, klasifikasi, asesmen, pilihan temuan, sertakan temuan belum diverifikasi (default ya, berlabel), sertakan temuan ditolak (default tidak), rincian hipotesis AI, tingkat rincian bukti, penyamaran email/host internal/kode, teks analis (ringkasan, tujuan, keterbatasan, kesimpulan).

Versi dan ekspor: *Buat pratinjau* → *Simpan sebagai versi beku* → ekspor PDF/DOCX/JSON/CSV. Riwayat ekspor menampilkan waktu, versi, ukuran, SHA-256 berkas, dan pengguna; *Simpan salinan…* menyalin berkas dari workspace ke lokasi pilihan pengguna.

## 2. Remediasi

Papan per proyek dengan enam kolom status (Figma 18 memuat empat). Detail item: rincian, temuan terkait (hanya yang tervalidasi), catatan dan progres (≤ 99% sebelum verifikasi), perubahan status beralasan, verifikasi berbukti dengan *Setujui dan selesaikan* / *Tolak bukti*, dan riwayat status. Aturan lengkap: ADR-0024.

## 3. Ikhtisar

Semua angka dihitung dari basis data workspace saat halaman dibuka (`DashboardQueries`), dengan filter proyek: temuan belum selesai, terkonfirmasi, belum divalidasi, remediasi terselesaikan; severity temuan belum selesai; kemajuan validasi; kemajuan remediasi per status dan lewat tenggat; cakupan (aset dengan impor, asesmen dengan impor, temuan yang sudah diputuskan); status analisis AI (temuan dianalisis, ditinjau, data keluar perangkat, label terbaru); lima prioritas teratas dari peringkat terakhir; aktivitas terakhir dari `audit_log`.

## 4. Keterbatasan yang diketahui

- Persetujuan verifikasi dilakukan oleh analis yang sama yang mencatat perbaikan; pemisahan tugas dua orang tidak dapat ditegakkan pada aplikasi pengguna tunggal.
- Verifikasi otomatis lewat impor ulang hasil pemindaian belum ada; bukti uji ulang dimasukkan manual.
- Format SARIF dan HTML (tombol di Figma 20) tidak disediakan; diganti PDF/DOCX/JSON/CSV sesuai permintaan.
- PDF tanpa hyphenation dan tanpa daftar isi bertautan; DOCX memakai Calibri/Consolas tanpa font tertanam.
- Penyamaran berbasis pola; pratinjau tetap harus diperiksa sebelum dibagikan.
- KEV/EPSS belum diambil (lihat [10](10-sumber-data-eksternal.md)); bagian prioritas hanya memuat kriteria yang tersedia.
- Uji otomatis berjalan di Linux, Windows, dan macOS pada GitHub Actions; belum ada uji manual di Windows atau macOS.
