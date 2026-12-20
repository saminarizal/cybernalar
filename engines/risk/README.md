# engines/risk — skor prioritas risiko

Tidak ada proses terpisah untuk modul risiko. Sesuai ADR-0018, perhitungan skor prioritas diimplementasikan
di .NET (lapisan Application/Domain) agar dapat diuji deterministik dan tidak bergantung pada engine Python.
Folder ini ada untuk menjaga struktur repositori yang disepakati dan menunjuk ke implementasinya.

Status: belum diimplementasikan. Skema sudah menegakkan aturannya: `risk_scores` hanya untuk temuan
dengan keputusan `confirmed` atau `fixed_verified` (trigger `trg_risk_requires_confirmed`) dan bersifat
append-only. Dasbor menampilkan kartu "Prioritas teratas" dengan penjelasan bahwa skor belum dihitung,
bukan angka contoh.
