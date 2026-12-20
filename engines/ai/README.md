# engines/ai — analisis AI (direncanakan)

Belum ada kode di folder ini. Modul analisis AI (klasifikasi hipotesis XAI-VD, penjelasan SHAP/LIME,
narasi LLM lokal) dijadwalkan setelah importer hasil alat tersedia; lihat `docs/12-roadmap-dan-checklist.md`
dan `docs/05-desain-ai-dan-xai.md`.

Keputusan yang sudah ada:

- Inferensi berjalan di proses engine lokal (`engines/security`), hanya mendengarkan di `127.0.0.1`
  dengan token sesi (ADR-0010).
- Hipotesis AI disimpan terpisah dari keputusan validasi manusia dan tidak pernah mengubahnya
  (lihat skema `ai_analyses`, `validation_decisions`).
- Model jarak jauh memerlukan persetujuan per proyek (`cloud_consents`) dan dinonaktifkan dalam mode luring.

Aplikasi desktop menampilkan modul "Analis AI" sebagai item navigasi nonaktif berlabel fase berikutnya.
