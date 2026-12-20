# ADR-0007 — Skor prioritas transparan
- **Status:** Proposed · direvisi oleh ADR-0022 (kriteria tak tumpang-tindih, TOPSIS kandidat, prio-v1 baseline)
- **Keputusan:** Prioritas = jumlah berbobot komponen yang terlihat (06 §2), dikelompokkan menurut status validasi manusia. Hipotesis AI hanya mengurutkan di dalam kelompok `Belum divalidasi`. Rumus diberi versi (`prio-v1`).
- **Konsekuensi:** (+) setiap posisi dapat dijelaskan dan diaudit. (−) bobot adalah penilaian desain dan harus diuji sensitivitasnya di Lab.
