# Changelog

Format mengikuti [Keep a Changelog](https://keepachangelog.com/id/1.1.0/), versi mengikuti [SemVer 2.0](https://semver.org/lang/id/).
Versi produk ditulis di `Directory.Build.props`; proses rilis di [docs/release](docs/release/README.md).

## [Belum dirilis]

## [0.1.0-rc.1] - 2026-12-23
Kandidat rilis pertama, pra-rilis. QA memutuskan belum siap untuk produksi; lihat [catatan rilis](docs/release/notes/v0.1.0-rc.1.md).

### Ditambahkan
- Aplikasi desktop Avalonia / .NET 10: workspace SQLite lokal, log audit berantai hash, cadangan terenkripsi opsional dan pemulihan, proyek, otorisasi, aset, cakupan, pencarian global, preferensi, tema terang dan gelap.
- Engine lokal Python 3.12 (loopback dan token sesi): importer SARIF 2.1.0, Semgrep, Bandit, Trivy, OSV-Scanner, ZAP; normalisasi, sidik jari, dan korelasi; penyamaran rahasia saat impor.
- Validasi manusia dengan alasan wajib; bukti dengan hash SHA-256.
- AI Intelligence Engine: analisis terstruktur dari Ollama lokal (penyedia jarak jauh hanya dengan persetujuan per proyek), basis pengetahuan RAG, prioritas `prio-v1` dan kandidat TOPSIS dengan analisis sensitivitas, kerangka eksperimen A sampai D.
- Remediasi 6 status dengan verifikasi berbukti dan persetujuan; laporan berversi dari isi beku dengan ekspor PDF, DOCX, JSON, CSV; ikhtisar dari basis data.
- Dokumentasi dan uji QA: skenario gagal, keamanan, aksesibilitas, luring, performa, evaluasi heuristik, register cacat.
- Distribusi: installer Windows per pengguna, DMG macOS Apple Silicon dan Intel dengan engine Python terbundel, `SHA256SUMS.txt`, SBOM CycloneDX, `THIRD-PARTY-NOTICES.txt`, atestasi provenance build, uji instal/jalan/uninstal otomatis, cek reprodusibilitas.
- Opsi `--check-engine`; laporan crash lokal yang menyamarkan path.
- Website resmi (`website/`).

### Diketahui
- Cacat terbuka DEF-QA-01, 02, 04 sampai 13 (`docs/qa/defect-register.md`), 6 di antaranya Mayor.
- Paket tidak ditandatangani dengan Authenticode/Developer ID dan tidak dinotarisasi.

[Belum dirilis]: https://github.com/saminarizal/cybernalar/compare/v0.1.0-rc.1...HEAD
[0.1.0-rc.1]: https://github.com/saminarizal/cybernalar/releases/tag/v0.1.0-rc.1
