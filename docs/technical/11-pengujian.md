# 11 — Testing Documentation

> Rencana uji: [docs/qa/test-plan.md](../qa/test-plan.md) · Kasus uji: [test-cases.md](../qa/test-cases.md) · Laporan eksekusi: [test-execution-report.md](../qa/test-execution-report.md) · Register cacat: [defect-register.md](../qa/defect-register.md)

## 1. Strategi
| Lapis | Kerangka | Lokasi | Isi |
|---|---|---|---|
| Unit dan integrasi .NET | xUnit v3 | `tests/CyberNalar.Tests` | Aturan domain, layanan, repositori SQLite nyata, migrasi, laporan (PDF dibaca dengan PdfPig, DOCX dengan Open XML SDK), cadangan, skenario gagal, kinerja |
| UI headless | Avalonia.Headless.XUnit | `tests/CyberNalar.Desktop.Tests` | Navigasi semua modul, aksesibilitas, regresi usabilitas, tangkapan layar 29 layar × 2 tema |
| Engine | pytest | `engines/security/tests` | Importer dengan fixture nyata, keamanan impor, API job, AI (penyedia tiruan, grounding, prompt injection, privasi), KB, prioritas (dibandingkan dengan `pymcdm`), skenario gagal, kinerja |
| Kontrak | Python | `contracts/ipc/v1/test_contracts.py` | Contoh valid dan tidak valid terhadap JSON Schema |
| Skema | Python | `tools/db/test_schema.py` | Integrity check, foreign key, pemindahan data antar-migrasi, pemicu |
| Paket | PowerShell, shell | `installer/windows/test_installer.ps1`, `installer/macos/test_dmg.sh` | Pasang, jalankan, periksa engine, hapus |
| Statis | Analyzer .NET `latest-recommended`, ruff, mypy | CI | Gaya dan tipe |
| Dependensi | `dotnet list package --vulnerable`, pip-audit | CI | Kerentanan diketahui |
| Desain | `build_tokens.py --check`, `build_icons.py --check`, `build_brand_assets.py --check`, `sync_formats.py --check` | CI | Token, kontras, ikon, logo, daftar format |

## 2. Fixture
Fixture importer berasal dari laporan yang dihasilkan alat itu sendiri:

- Bandit dan Semgrep dijalankan lokal.
- Trivy, OSV-Scanner, ZAP, dan alat 0.2.0 dijalankan di CI terhadap `tests/sample-apps/vulnlab-portal`, aplikasi uji yang sengaja rentan dan hanya berjalan di 127.0.0.1.
- OpenVAS diuji dengan pemindaian sungguhan di CI (run 51513249168, 19 hasil).
- Burp Suite dan Nessus memakai contoh ekspor publik DefectDojo (BSD-3-Clause), sehingga tingkat dukungannya L2.

## 3. Hasil eksekusi 0.2.0 (commit `3641bd0`)
| Suite | Run CI | Ubuntu | Windows | macOS |
|---|---|---|---|---|
| .NET unit dan integrasi | build-desktop 51547448740 | 157/157 | 157/157 | 157/157 |
| UI headless | build-desktop 51547448740 | 28/28 | 28/28 | 28/28 |
| Engine pytest | test-ai-engine 51547448879 | 208 lulus | 207 lulus, 1 dilewati (uji symlink) | 208 lulus |
| Uji paket | release 51547560791 | — | 21/21 (`windows-2025`) | 15/15 (`macos-15` arm64) |
| Reproduktibilitas | release 51547560791 | — | Build .NET 254 berkas dan engine 3.802 berkas identik; installer dan DMG berbeda | |

Semua cacat QA 0.1 kecuali DEF-QA-13 diperbaiki dan punya uji regresi.

## 4. Pengujian non-fungsional
| Jenis | Bukti | Hasil |
|---|---|---|
| Keamanan | TC-SEC-01…07, `test_import_safety.py` | Lulus. Belum ada fuzzing dan uji penetrasi (AUD-13) |
| Luring | TC-OFF-01…03 | Lulus |
| Aksesibilitas | `AccessibilityTests`, `tools/qa/contrast.py` | Otomatis lulus; tanpa uji pembaca layar (AUD-10) |
| Kinerja | `PerformanceTests`, `test_performance.py` | Satu pengukuran per lingkungan; sensitivitas 2.000 temuan dibatasi < 60 s di CI |
| Usabilitas | Instrumen T1–T9 dan SUS di `docs/qa/instruments/` | Belum dijalankan dengan peserta (AUD-03) |

## 5. Celah pengujian
- Cakupan kode tidak diukur (AUD-09).
- Tidak ada uji manual di perangkat pengguna atau di Windows 10/11 klien (AUD-02).
- Tidak ada uji end-to-end dengan Ollama sungguhan di suite rutin. Model nyata hanya dipakai di workflow eksperimen.
- Tidak ada fuzzing importer (AUD-13).

## 6. Menjalankan uji secara lokal
```bash
# .NET (perlu .NET SDK 10 dan akses NuGet)
dotnet test CyberNalar.slnx -c Release

# Engine
cd engines/security
uv sync --locked
uv run ruff check . && uv run ruff format --check . && uv run mypy
uv run pytest

# Kontrak, skema, dan sinkronisasi format (dari akar repositori, seperti di CI)
uv run --no-project python tools/db/test_schema.py
uv run --no-project --with "jsonschema>=4.23" python contracts/ipc/v1/test_contracts.py
uv run --no-project --with "defusedxml>=0.7" python scripts/sync_formats.py --check
```
Uji symlink dilewati di Windows karena memerlukan hak khusus.
