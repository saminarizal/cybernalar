# Protokol Sesi Uji Usabilitas dan SUS

1. **Persetujuan.** Jelaskan tujuan (menilai aplikasi, bukan peserta), rekaman layar/suara (opsional), hak berhenti
   kapan saja, dan penyimpanan data anonim (ID P01, P02, …). Minta persetujuan tertulis sebelum mulai. Ikuti aturan
   etika penelitian Universitas Bina Sarana Informatika bila berlaku.
2. **Kuesioner awal.** Peran, lama pengalaman keamanan aplikasi, alat yang biasa dipakai (tanpa data identitas).
3. **Latihan think-aloud** (1 menit, tugas non-CyberNalar).
4. **Tugas T1–T9** ([task-scenarios.md](task-scenarios.md)) berurutan; moderator tidak membantu kecuali peserta
   buntu > 2 menit (dicatat sebagai bantuan). Catat di `tasks.csv`:
   `participant,task,completed,seconds,errors,assists`.
5. **SUS** setelah semua tugas: 10 butir SUS (Brooke, 1996). Untuk peserta berbahasa Indonesia, pakai adaptasi
   Indonesia SUS dari Sharfina & Santoso (2016) apa adanya (jangan menerjemahkan ulang). Catat di `sus.csv`:
   `participant,q1,...,q10` (1–5).
6. **Wawancara singkat**: tiga hal paling membingungkan, satu hal paling membantu.
7. **Analisis**: `python3 tools/qa/sus_score.py sus.csv tasks.csv` → skor SUS (rerata, SD, median), tingkat
   penyelesaian, median waktu, kesalahan per peserta. Laporkan n; dengan n < 5 sebut hasilnya eksploratif.
   Interpretasi skor SUS dapat memakai skala adjektif Bangor, Kortum & Miller (2009).

Jumlah peserta disarankan: minimal 5 untuk menemukan sebagian besar masalah usabilitas berat secara eksploratif;
untuk klaim statistik SUS, lebih banyak.

Rujukan:
- Brooke, J. (1996). SUS: A "quick and dirty" usability scale. Dalam *Usability Evaluation in Industry*. Taylor & Francis.
- Sharfina, Z., & Santoso, H. B. (2016). An Indonesian adaptation of the System Usability Scale (SUS). *ICACSIS 2016*.
- Bangor, A., Kortum, P., & Miller, J. (2009). Determining what individual SUS scores mean: Adding an adjective rating scale. *Journal of Usability Studies*, 4(3).
