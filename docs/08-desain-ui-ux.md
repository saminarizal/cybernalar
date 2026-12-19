# 08 — Desain UI/UX: Modern Enterprise Security 2027

> Status: Draft Phase 0 · **logo resmi belum diterima** (D10)

## 1. Logo dan identitas
- Logo resmi CyberNalar dipakai **tanpa mengubah bentuk, tipografi, atau identitas merek**. Diterima 2026-12-19 sebagai 4 PNG dan disimpan apa adanya di `assets/brand/original/` (hash SHA-256 dicatat di `assets/brand/derived/manifest.json`).
- Turunan dibuat otomatis oleh `scripts/build_brand_assets.py` dan diperiksa CI: (1) logo horizontal dipotong ruang kosongnya; (2) ikon aplikasi: kanvas terang di luar kotak membulat dibuat transparan agar tidak tampil sebagai kotak terang di taskbar/Dock; (3) perubahan ukuran. Tidak ada perubahan bentuk, warna, atau tipografi.
- Logo horizontal versi gelap dipakai di mode gelap (latar `#0B1626` sama dengan latar logo), versi terang di mode terang.
- Warna UI diambil dari piksel logo (design-system/tokens.json). Hijau logo versi terang `#0E9F63` hanya 3,4:1 di atas putih, jadi untuk teks/tombol mode terang dipakai `#0A7F4F` (5,05:1); `#0E9F63` tetap dipakai pada logo itu sendiri.
- SVG belum tersedia; bila ada, ikon dapat dibuat lebih tajam pada ukuran kecil.

## 2. Arah visual
| Aspek | Keputusan |
|---|---|
| Mode | Gelap sebagai default (lingkungan SOC), terang tersedia |
| Kepadatan | Tabel padat dengan opsi "nyaman"; kolom dapat diatur dan disimpan |
| Tipografi | Sans untuk UI, monospace untuk kode/path/hash |
| Warna severity | Skala yang lolos kontras WCAG AA, **selalu disertai teks + ikon** (tidak bergantung warna) |
| Hipotesis AI | Lencana bergaris putus-putus + label "Hipotesis AI" |
| Terverifikasi | Lencana solid + nama validator + waktu |
| Fitur belum dibangun | Tampil dengan label **"Direncanakan"**, tidak dapat diklik (konvensi CiteNalar) |
| Bahasa | Indonesia (default), Inggris |

## 3. Arsitektur informasi
| Menu | Isi |
|---|---|
| Ringkasan | Status Engagement aktif, temuan per status validasi, antrean teratas |
| Penugasan | Daftar Engagement, cakupan, catatan otorisasi |
| Impor | Seret-lepas berkas, deteksi format, pratinjau sebelum simpan |
| Temuan | Tabel utama: filter (alat, CWE, severity, validasi, hipotesis, KEV) |
| Detail temuan | Panel tiga kolom: **Bukti** · **Penjelasan AI** · **Validasi** |
| Prioritas | Antrean remediasi + "Mengapa di posisi ini?" |
| Laporan | Pembuat laporan, riwayat ekspor |
| Lab | Eksperimen riset, dataset, metrik (lihat 09) |
| Data intel | Versi snapshot KEV/EPSS/CWE/OSV, tanggal, pembaruan opt-in |
| Pengaturan | Bahasa, tema, batas impor, mode luring, model |
| Audit | Log kejadian, verifikasi rantai hash |

## 4. Layar kunci: Detail temuan
```
┌ Judul temuan · CWE-89 · Semgrep 1.x · src/api/user.py:42 ─────────────┐
│ [Dilaporkan: Tinggi]  [Hipotesis AI ┆ Kemungkinan positif benar 0.81]  │
│ [Validasi: Belum divalidasi]                                          │
├──────────── Bukti ────────┬──── Penjelasan AI ─────┬──── Validasi ────┤
│ Potongan kode + sorotan   │ SHAP: kontribusi fitur │ Pilih status     │
│ Alat lain yang melapor    │ LIME: token tersorot   │ Alasan (wajib)   │
│ Data intel (KEV/EPSS)     │ Keterbatasan penjelasan│ Rujuk bukti      │
│ Berkas impor + hash       │ Versi model, seed      │ [Simpan]         │
└───────────────────────────┴────────────────────────┴──────────────────┘
```
(Contoh angka 0.81 di atas hanyalah ilustrasi tata letak, bukan hasil model.)

## 5. Keadaan kosong dan kesalahan
- Tanpa Engagement: ajakan membuat Penugasan terlebih dahulu, dengan penjelasan mengapa otorisasi dibutuhkan.
- Format tidak dikenali: sebutkan format yang didukung dan tautan ke Manual.
- Model tidak tersedia: hipotesis dinonaktifkan dengan pesan jelas; fitur lain tetap jalan.

## 6. Aksesibilitas
Navigasi papan ketik penuh, fokus terlihat, label pembaca layar, kontras AA, tidak ada informasi yang hanya disampaikan oleh warna.

## 7. Berkas desain Figma (status 20 Des 2026)

Berkas: https://www.figma.com/design/bwELeYGiG9mQt9jCYYdia2

| Halaman | Isi |
| --- | --- |
| 01 — Foundations | Variabel warna (mode Dark/Light), tipografi Inter + JetBrains Mono, logo resmi sebagai aset |
| 02 — Components, 03 — Security components | Komponen dengan state; badge severity, status validasi, hipotesis AI, bukti, panel temuan |
| 05 — Wireframes | 24 wireframe low-fi dengan catatan per layar |
| 06 — Desktop screens · hi-fi | 24 layar hi-fi mode gelap (x=100) dan terang (x=1640), satu varian state (07b), prototipe J1–J6, kartu skenario uji usability |

Alur prototipe (mode gelap):

| Flow | Layar |
| --- | --- |
| J1 · Mulai pertama kali | 01 → 02 → 03 → 04 → 05 |
| J2 · Proyek dan izin | 06 → 07 → 07b → 08 |
| J3 · Impor hasil | 09 → 10 → 11 → 12 |
| J4 · Tinjau dan validasi dengan AI | 12 → 13 → 15 → 16 |
| J5 · Remediasi dan verifikasi | 16 → 18 → 21 |
| J6 · Laporan | 19 → 20 |

Semua angka, nama proyek, dan temuan di layar adalah data contoh desain. Skenario uji usability belum dijalankan; targetnya masih hipotesis. Tindak lanjut: sinkronkan `design-system/tokens.json` dengan variabel Figma (mis. kanvas terang #F4F7FA).
