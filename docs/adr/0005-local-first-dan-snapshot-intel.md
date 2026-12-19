# ADR-0005 — Local-first dan data intel sebagai snapshot
- **Status:** Proposed
- **Konteks:** Kueri per-CVE ke API pihak ketiga membocorkan daftar kerentanan sistem pengguna; NVD tidak lagi memperkaya sebagian besar CVE (sejak 15 April 2026).
- **Keputusan:** Default luring tanpa telemetri. KEV, EPSS, CWE (dan OSV kemudian) diunduh sebagai berkas lengkap atas perintah pengguna, diverifikasi, disimpan bertanggal. Tidak ada kueri per-CVE di mode produk.
- **Konsekuensi:** (+) privasi; berfungsi tanpa internet. (−) data bisa basi → UI menampilkan umur data; ukuran unduhan lebih besar.
