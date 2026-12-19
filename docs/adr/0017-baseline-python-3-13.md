# ADR-0017 — Baseline Python 3.13 untuk engine
- **Status:** Accepted (2026-12-20)
- **Konteks:** Status rilis Python (Des 2026): 3.12 dan 3.13 hanya menerima perbaikan keamanan (berakhir Okt 2028 dan Okt 2029); 3.14 dan 3.15 menerima perbaikan bug. Pustaka ML (SHAP, LIME, scikit-learn, Chroma) perlu wheel untuk versi yang dipakai.
- **Keputusan:** Runtime engine yang dibundel adalah Python 3.13. CI menguji 3.12, 3.13, 3.14. Pindah ke 3.14 setelah semua dependensi ML punya wheel untuk ketiga OS dan lolos uji di CI. Dependensi dikunci dengan hash (`uv pip compile --generate-hashes`).
- **Konsekuensi:** (+) ketersediaan wheel paling luas. (−) 3.13 sudah fase keamanan saja; perlu jadwal migrasi.
