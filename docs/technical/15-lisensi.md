# 15 — Software License Documentation

> Berkas: [LICENSE](../../LICENSE), [NOTICE](../../NOTICE) · Daftar komponen paket: `THIRD-PARTY-NOTICES.txt` di setiap paket rilis dan SBOM CycloneDX di halaman rilis

## 1. Lisensi CyberNalar
| Butir | Nilai |
|---|---|
| Lisensi kode sumber | Apache License 2.0 |
| Pernyataan hak cipta | Copyright 2026 Samin Arizal and CyberNalar contributors |
| Lingkup | Kode aplikasi desktop dan engine, skema basis data, kontrak IPC, skrip, situs, dan dokumentasi di repositori `saminarizal/cybernalar` |
| Merek | Nama dan logo CyberNalar (`assets/brand/original`) mengidentifikasi proyek. Apache-2.0 pasal 6 tidak memberikan hak atas merek |

Apache-2.0 mengizinkan penggunaan, modifikasi, dan distribusi, termasuk untuk tujuan komersial, dengan syarat menyertakan lisensi dan NOTICE, menandai berkas yang diubah, dan tidak memakai merek tanpa izin. Lisensi ini memberikan lisensi paten dari kontributor dan tanpa jaminan apa pun. Teks lengkapnya yang berlaku, bukan ringkasan ini.

Catatan untuk pencatatan ciptaan: lisensi sumber terbuka tidak menghapus hak cipta pencipta. Pencatatan ciptaan dan lisensi Apache-2.0 dapat berjalan bersamaan. Ketentuan pencatatan, termasuk tentang bantuan alat AI dalam penulisan kode, sebaiknya dikonfirmasi ke DJKI atau sentra HKI kampus. Dokumen ini bukan nasihat hukum.

## 2. Komponen yang dibundel dalam paket rilis
Paket 0.2.0 memuat 81 komponen pihak ketiga per platform. Pemeriksaan build mencatat 0 komponen tanpa lisensi dan 0 tanpa teks lisensi.

| Lisensi | Jumlah (paket Windows) | Contoh |
|---|---|---|
| MIT | 55 | Avalonia, SkiaSharp, HarfBuzzSharp, CommunityToolkit.Mvvm, Microsoft.Extensions.*, Microsoft.Data.Sqlite, DocumentFormat.OpenXml, runtime .NET, FastAPI, Pydantic, anyio |
| Apache-2.0 | 9 | SQLitePCLRaw.*, Serilog.*, opentelemetry-api |
| BSD-3-Clause | 9 | httpx, httpcore, uvicorn, starlette, click, idna, psutil, pypdf, python-dotenv |
| PSF-2.0 | 3 | CPython, typing_extensions, defusedxml |
| OFL-1.1 | 2 | Fon Inter dan JetBrains Mono |
| MPL-2.0 | 1 | certifi |
| BSD-3-Clause AND 0BSD AND MIT AND Zlib AND CC0-1.0 | 1 | NumPy |
| Lisensi tersendiri | 1 | Avalonia.Angle.Windows.Natives (teks lengkap di THIRD-PARTY-NOTICES) |

Kewajiban yang dipenuhi:

- teks lisensi dan pemberitahuan hak cipta disertakan di `THIRD-PARTY-NOTICES.txt`;
- komponen MPL-2.0 (certifi) tidak dimodifikasi;
- fon OFL tidak dijual terpisah dan tidak diganti namanya.

Komponen yang hanya dipakai untuk pengembangan dan uji tidak dibundel, misalnya xUnit, PdfPig, pytest, ruff, mypy, pymcdm, dan matplotlib.

## 3. Komponen dan konten yang tidak dibundel
| Komponen | Hubungan | Lisensi |
|---|---|---|
| Alat keamanan (Semgrep, Bandit, Trivy, OSV-Scanner, ZAP, Gitleaks, Grype, pip-audit, npm audit, KICS, Hadolint, ModelScan, ModelAudit, Nuclei, promptfoo, garak, Burp Suite, Nessus, OpenVAS, Dependency-Check, Checkov, CodeQL) | CyberNalar hanya membaca berkas laporan. Alat dipasang dan dijalankan pengguna | Ketentuan masing-masing pemilik, sebagian komersial (Burp Suite, Nessus) atau berpembatasan (aturan Semgrep Registry, CodeQL). Lisensi tercatat di katalog alat dan layar Import |
| Ollama dan model (`qwen3:4b`, `nomic-embed-text`) | Dipanggil lewat API lokal | Model bawaan berlisensi Apache-2.0 menurut penerbitnya; model lain mengikuti penerbitnya |
| Sumber basis pengetahuan | Dimuat pengguna | CWE Terms of Use; OWASP CC BY-SA 4.0; NIST SP 800-218 karya pemerintah AS; CVE Terms of Use; GitHub Advisory Database CC BY 4.0 |
| OWASP Benchmark Python | Data penelitian, diunduh saat eksekusi dan tidak di-commit | GPL-3.0 |
| Contoh ekspor DefectDojo | Fixture uji Burp dan Nessus | BSD-3-Clause |

Rujukan dari sumber CC BY dan CC BY-SA yang muncul di analisis atau laporan membawa sumber, versi, lisensi, dan URI sebagai atribusi.

## 4. Hal yang tidak diklaim
CyberNalar tidak mengklaim kepemilikan atas komponen di §2 dan §3, atas model AI pihak ketiga, atau atas nama dan merek dagang pihak ketiga. CyberNalar juga tidak mengklaim sertifikasi atau kepatuhan formal terhadap standar keamanan mana pun.

## 5. Pemeliharaan kepatuhan lisensi
Lihat [14](14-pemeliharaan.md) §2. Setiap dependensi baru harus punya lisensi yang terbaca oleh `third_party_notices.py`. Lisensi copyleft kuat (GPL, AGPL) tidak boleh masuk paket rilis tanpa keputusan tertulis pemilik proyek.
