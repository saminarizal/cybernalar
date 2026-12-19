# 06 — Prioritisasi Remediasi yang Transparan

> Status: Draft Phase 0 · usulan, angka bobot **belum** final (ditetapkan di Phase 5 dan dikaji di Lab)

## 1. Prinsip
Skor prioritas adalah **penjumlahan komponen yang terlihat**, bukan keluaran model kotak hitam. Setiap komponen ditampilkan beserta sumber datanya dan tanggal snapshot.

## 2. Komponen usulan
| Komponen | Sumber | Catatan |
|---|---|---|
| Keparahan dasar | Severity alat (dipetakan) atau CVSS dari CNA bila ada | NVD tidak lagi memberi skor sendiri untuk sebagian besar CVE (10 §3) |
| Eksploitasi diketahui | CISA KEV | Biner; bobot tinggi |
| Kemungkinan eksploitasi | EPSS (probabilitas + persentil) | Hanya untuk temuan ber-CVE (SCA/kontainer) |
| Status validasi manusia | Validation | `Terkonfirmasi` menaikkan; `Positif palsu`/`Tidak berlaku` mengeluarkan dari antrean |
| Hipotesis AI | Hypothesis | **Hanya mengurutkan di dalam** kelompok `Belum divalidasi`; tidak dapat menaikkan temuan melewati temuan terkonfirmasi |
| Kekritisan aset | Input analis per Engagement | Mis. internet-facing, data pribadi |
| Korelasi lintas alat | Cluster | Dilaporkan oleh ≥2 alat independen |

## 3. Bentuk rumus (draf)
`Skor = w1·Keparahan + w2·KEV + w3·EPSS_persentil + w4·Aset + w5·Korelasi`, lalu dikelompokkan menurut status validasi. Versi rumus (`prio-v1`) disimpan bersama setiap skor.

## 4. Antrean remediasi
Urutan: Terkonfirmasi (skor menurun) → Belum divalidasi (skor menurun, hipotesis AI sebagai pengurut kedua) → Perlu bukti tambahan. Setiap baris menampilkan "Mengapa di posisi ini?" yang merinci komponen.

## 5. Keterbatasan yang didokumentasikan
- Temuan SAST murni tidak memiliki CVE sehingga KEV/EPSS tidak berlaku.
- EPSS adalah probabilitas populasi, bukan untuk lingkungan Anda.
- Bobot adalah penilaian desain; sensitivitasnya diuji di Lab.
