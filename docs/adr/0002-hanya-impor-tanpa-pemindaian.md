# ADR-0002 — Hanya impor, tanpa pemindaian aktif
- **Status:** Superseded sebagian oleh ADR-0025 (2026-12-27). Semula Accepted (2026-12-19, keputusan pengguna); impor berkas tetap didukung.
- **Konteks:** Prinsip "hanya penilaian yang diotorisasi"; risiko hukum dan etika pemindaian aktif; insiden supply chain pada pemindai populer (Trivy, Maret 2026).
- **Keputusan:** v1 hanya membaca berkas hasil alat (SARIF, JSON, XML). Tidak ada SAST/DAST bawaan, tidak ada lalu lintas jaringan ke target.
- **Konsekuensi:** (+) permukaan serangan dan risiko penyalahgunaan kecil; tidak bergantung pada biner pemindai. (−) pengguna harus menjalankan alat sendiri; kualitas masukan bergantung alat. Pemindaian bawaan dapat dipertimbangkan lewat ADR baru setelah v1.
