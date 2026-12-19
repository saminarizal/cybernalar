# ADR-0009 — Masukan tidak tepercaya dan supply chain
- **Status:** Proposed
- **Konteks:** Berkas hasil pemindaian dapat dibuat atau dimodifikasi penyerang; ekosistem alat keamanan sendiri pernah disusupi (Trivy, Maret 2026).
- **Keputusan:** Parser berjalan di proses worker dengan batas ukuran/waktu/memori; XML tanpa DTD/entitas eksternal; ZIP tidak didukung di MVP; rahasia disamarkan saat impor. CI mem-pin semua GitHub Action ke commit SHA, dependensi dikunci ber-hash, SBOM per rilis, model hanya format aman dan terverifikasi SHA-256.
- **Konsekuensi:** (+) ketahanan terhadap berkas berbahaya dan dependensi yang disusupi. (−) sedikit overhead kinerja dan pemeliharaan pin.
