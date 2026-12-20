# 06 — Prioritisasi Risiko Kontekstual

> Status: Diimplementasikan di engine (`app/prioritization`, 2026-12-20). TOPSIS adalah **kandidat** yang dievaluasi, `prio-v1` dan severity saja adalah **baseline**. Keputusan: [ADR-0022](adr/0022-prioritisasi-topsis-di-engine.md), menggantikan bentuk rumus draf ADR-0007 dan lokasi perhitungan ADR-0018. Tidak ada klaim bahwa TOPSIS lebih baik sebelum ada hasil eksperimen ([16](16-kerangka-eksperimen.md)).

## 1. Prinsip
- Severity teknis **selalu** ditampilkan terpisah dari peringkat kontekstual.
- Setiap peringkat menyimpan metode dan versinya, bobot, nilai kriteria per temuan beserta asal datanya, data yang diimputasi, temuan yang dikecualikan, dan hasil uji sensitivitas.
- Keputusan analis menjadi gerbang, bukan bobot: temuan yang diputuskan positif palsu, tidak berlaku, duplikat, risiko diterima, atau perbaikan terverifikasi dikeluarkan dari peringkat dengan alasan tercatat.

## 2. Pemilihan kriteria (tanpa tumpang-tindih)
Kandidat dari permintaan riset — severity teknis, CVSS, kualitas bukti, kekritisan aset, dampak bisnis, status validasi, urgensi remediasi — digabung menjadi empat kriteria agar tidak ada yang dihitung dua kali:

| Kriteria | Sumber dan pemetaan | Yang digabung dan alasannya |
|---|---|---|
| C1 `technical_severity` (0–10) | CVSS dasar dari CNA bila ada; jika tidak, severity alat dipetakan ke titik tengah pita kualitatif CVSS v3.x (kritis 9,5; tinggi 7,95; sedang 5,45; rendah 2,0; info 0) | CVSS dan severity alat mengukur hal yang sama; hanya satu yang dipakai |
| C2 `exploitation_evidence` (0–1) | CISA KEV = 1; selain itu probabilitas EPSS | "Urgensi remediasi" diwakili bukti eksploitasi; tenggat KEV tidak ditambahkan lagi |
| C3 `asset_criticality` (1–5) | Penilaian analis per aset (`assets.criticality`) | "Dampak bisnis" dan "kekritisan aset" digabung |
| C4 `evidence_confidence` (0–1) | Terkonfirmasi analis = 1,0; selain itu rata-rata sinyal: keyakinan alat (tinggi 0,8 / sedang 0,5 / rendah 0,2), korelasi lintas alat (≥2 alat 0,8, selain itu 0,5), hipotesis AI bila diizinkan (positif benar 0,8 / bukti tidak cukup 0,5 / positif palsu 0,2), perlu investigasi 0,4 | "Kualitas bukti" dan "status validasi" digabung; status validasi lainnya menjadi gerbang (§1) |

Semua kriteria berarah benefit. Angka pemetaan C4 adalah pilihan desain yang transparan, bukan hasil kalibrasi; sensitivitasnya ikut diuji (§6).

## 3. Normalisasi dan agregasi
| Metode | Normalisasi | Agregasi | Sifat |
|---|---|---|---|
| `topsis` (kandidat) | vektor (L2) per kriteria | jarak ke solusi ideal positif/negatif, skor kedekatan 0–1 | relatif terhadap himpunan temuan; peringkat dapat berubah bila temuan ditambah (diuji di §6) |
| `prio_v1` (baseline) | skala tetap per kriteria (tabel §2) | jumlah berbobot, 0–100 | absolut; skor temuan tidak bergantung temuan lain |
| `severity_only` (baseline) | — | C1 saja | perilaku alat apa adanya |

Seri dipecah secara deterministik (severity teknis, lalu id temuan).

## 4. Penentuan bobot
`equal` (bawaan), `entropy` (dari sebaran data; kriteria tanpa variasi berbobot ~0), `ahp` (matriks perbandingan berpasangan Saaty; rasio konsistensi dilaporkan bersama hasil, dan CR > 0,1 berarti matriks perlu ditinjau ulang), `custom`. Aplikasi saat ini hanya menyediakan `equal` dan `entropy`; AHP dan kustom tersedia di engine dan eksperimen.

## 5. Data hilang
Strategi `mean` (bawaan), `worst`, atau `best`; nilai pengisi dihitung per kriteria dari temuan yang datanya ada, dan setiap nilai yang diimputasi ditandai pada temuan. Kriteria yang kosong untuk semua temuan dibuang dan bobotnya dinormalisasi ulang; hal ini tercatat di hasil. Saat ini KEV/EPSS belum dimuat, sehingga C2 biasanya dibuang.

## 6. Analisis sensitivitas
- **Satu-per-satu (OAT):** setiap bobot dinaikkan/diturunkan 20% (bobot lain dinormalisasi ulang); dilaporkan Kendall τ minimum, irisan top-k, dan pergeseran peringkat maksimum.
- **Monte Carlo:** 500 sampel bobot Dirichlet (konsentrasi 50 di sekitar bobot terpilih, seed 20261220); dilaporkan peluang setiap temuan masuk top-k dan rentang peringkatnya.
- **Rank reversal:** setiap temuan (hingga 50) dihapus satu per satu, sisanya diperingkat ulang, lalu dihitung berapa penghapusan yang membalik urutan pasangan lain dan berapa pasangan terbanyak yang berbalik.

## 7. Penjelasan per temuan
Setiap baris peringkat memuat komponen per kriteria (nilai, nilai ternormalisasi, kontribusi, asal data, diimputasi atau tidak) dan ringkasan "dinaikkan oleh"/"ditahan oleh". Layar 15 menampilkannya bersama severity teknis yang terpisah.

## 8. Perbandingan baseline
Varian yang dievaluasi di kerangka eksperimen: A `severity_only`, `prio_v1` tanpa AI, TOPSIS tanpa AI (bobot sama dan entropi), TOPSIS dengan hipotesis B, D = TOPSIS dengan hipotesis C (bobot sama dan entropi). Metrik: AP, nDCG, precision@k terhadap label benchmark, dengan bootstrap berpasangan untuk selisih AP ([16](16-kerangka-eksperimen.md) §5).

## 9. Keterbatasan
- Temuan SAST murni tidak memiliki CVE sehingga KEV/EPSS tidak berlaku.
- EPSS adalah probabilitas populasi, bukan untuk lingkungan Anda.
- Pada benchmark publik kekritisan aset konstan, sehingga D hanya diuji pada C1 dan C4; manfaat C3 memerlukan proyek nyata dengan penilaian aset dan protokol peringkat ahli.
- TOPSIS relatif: menambah atau menghapus temuan dapat mengubah urutan temuan lain.
