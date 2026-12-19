# CyberNalar — Laporan Phase 1 (Project Initialization)

> Tanggal: 2026-12-19 · Repo: https://github.com/saminarizal/cybernalar (Apache-2.0)
> Status: **Kode fondasi selesai; seluruh CI hijau (commit `a47fe92`)**. Sisa gate keluar Phase 1: aplikasi dijalankan interaktif di T470.

## 1. Keputusan yang masuk Phase 1
| ID | Keputusan |
|---|---|
| D2 | Repo `saminarizal/cybernalar`; lisensi Apache-2.0 (usulan Phase 0, mohon konfirmasi bila ingin lain) |
| D4 | .NET 11 + MAUI 11 (`global.json` 11.0.100, `rollForward: latestFeature`) |
| D10 | Logo resmi diterima (4 PNG) |
| ADR-0010 | Accepted: token dibuat engine dan dikirim lewat handshake stdout (sama dengan CiteNalar), bukan stdin seperti draf Phase 0 |

## 2. Completed Tasks
| Item | Hasil |
|---|---|
| Struktur monorepo (pola CiteNalar): `desktop/`, `ai-engine/`, `design-system/`, `assets/brand/`, `scripts/`, `docs/` | ✅ |
| LICENSE (Apache-2.0), NOTICE (catatan merek), README, SECURITY, CHANGELOG, .gitignore, .editorconfig | ✅ |
| AI Engine (Python 3.12, uv, FastAPI): handshake `{"cybernalar_engine":"ready",…}`, bind 127.0.0.1 port dinamis, token Bearer 256-bit, cek `Host`, watchdog PID induk, `/v1/health`, `/v1/system/hardware`, `/v1/system/process`, `/v1/system/shutdown`, `/v1/capabilities` | ✅ |
| Kontrak plug-in `PLUGIN_API = 1` (Importer, HypothesisModel; `Hypothesis` menolak label tegas tanpa skor + atribusi SHAP/LIME) | ✅ antarmuka saja |
| `/v1/capabilities`: hanya `engine.core` berstatus `available`; 10 modul lain `planned` dengan fasenya | ✅ |
| Solution .NET 11 (`CyberNalar.slnx`): Domain, Application, Infrastructure, Shared, Desktop, Tests | ✅ ditulis, ⏳ belum dikompilasi |
| Domain: `Engagement` + `AuthorizationRecord` (impor hanya dalam jendela izin), `AiHypothesis`, `HumanValidation`, `FindingAssessment` (dua sumbu status, docs/03 §4–5) | ✅ ditulis + 16 metode tes |
| Infrastructure: `EngineProcessManager`, `EngineHttpClient` (diadaptasi dari CiteNalar yang sudah lulus CI) | ✅ |
| Desktop MAUI Blazor Hybrid + MudBlazor 9.14: shell, logo resmi gelap/terang, mode gelap default, halaman Ringkasan (status engine nyata + tabel modul), Tentang, daftar "Direncanakan" tidak bisa diklik | ✅ ditulis |
| Aset merek: logo asli tanpa perubahan + turunan (potong ruang kosong, ikon dengan latar luar transparan, resize) via `scripts/build_brand_assets.py --check` | ✅ |
| Design token dari piksel logo → CSS + C#, cek kontras WCAG AA otomatis (`scripts/build_tokens.py --check`) | ✅ |
| CI: `test-ai-engine`, `build-dotnet-core` (+ cek merek & token), `build-windows`, `build-macos`; semua Action dipin commit SHA; Dependabot | ✅ ditulis, ⏳ belum dijalankan |

## 3. Test Results (bukti)
| Uji | Lingkungan | Hasil |
|---|---|---|
| Engine: ruff check + ruff format --check + mypy strict | Linux, Python 3.13 | ✅ lulus |
| Engine: pytest — 22 tes (keamanan token/Host, endpoint, kapabilitas, kontrak hipotesis, **proses nyata**: handshake, listener hanya 127.0.0.1, token tidak bocor ke log, watchdog ≤ 5 dtk) | Linux, Python 3.13 | ✅ 22/22 |
| Design token sinkron + kontras AA (40 token) | Linux | ✅ |
| Aset merek sinkron dengan logo asli (hash + piksel) | Linux | ✅ |
| Engine (CI `test-ai-engine`): ruff, mypy, pytest | Ubuntu, Windows, macOS arm64 — Python 3.12 | ✅ |
| .NET (CI `build-dotnet-core`): 32 tes — domain, handshake, **integrasi .NET → engine Python nyata**; 0 skip | Ubuntu (32/32 lulus); Windows & macOS lulus | ✅ |
| Cek design token + aset merek (CI) | Ubuntu | ✅ |
| Build MAUI Windows: publish unpackaged `win-x64` (artefak CI, unsigned) | windows-latest | ✅ |
| Build Mac Catalyst `maccatalyst-arm64` (Mac Catalyst SDK net11.0 27.3) | runner `xcode-27` | ✅ setelah perbaikan K9 |

## 4. Known Issues
| ID | Masalah | Rencana |
|---|---|---|
| K1 | Kode C#/Razor tidak dapat dikompilasi di lingkungan pengembangan Claude (SDK .NET & NuGet diblokir) | **Selesai**: kompilasi pertama di CI lulus untuk semua proyek kecuali Mac Catalyst (K9) |
| K2 | `packages.lock.json` belum ada | **Selesai**: diambil dari log CI run pertama dan di-commit; locked mode aktif di CI (run `a47fe92` lulus) |
| K3 | Engine diuji lokal di Python 3.13; target bundel 3.12 | **Selesai**: CI lulus dengan 3.12 di 3 OS |
| K9 | Mac Catalyst SDK .NET 11 menolak `SupportedOSPlatformVersion` 15.0 (minimum 17.0) | **Selesai**: dinaikkan ke 17.0 → CyberNalar di Mac butuh **macOS 14 Sonoma+** (ADR-0008 diperbarui) |
| K10 | Peringatan CA1716: nama namespace `CyberNalar.Shared` memakai kata kunci VB `Shared` (sama seperti CiteNalar) | Kosmetik; dibiarkan demi konsistensi dengan CiteNalar |
| K4 | Peringatan Starlette: `httpx` di TestClient deprecated (disarankan `httpx2`) | Kosmetik; tinjau Phase 2 |
| K5 | Label runner `xcode-27` dan versi Xcode untuk Mac Catalyst SDK .NET 11 | **Selesai**: runner tersedia; pemilihan Xcode otomatis berhasil |
| K6 | Ikon dari PNG (belum ada SVG) | Periksa ketajaman ikon kecil di taskbar T470 |
| K7 | Aplikasi belum dijalankan interaktif | Uji di T470 (Windows) dan Mac pinjaman |
| K8 | Font UI memakai font sistem; font logo tidak dibundel | Putuskan font UI di Phase 2 (perlu lisensi OFL) |

## 5. Files Created
Root: `LICENSE`, `NOTICE`, `README.md`, `SECURITY.md`, `CHANGELOG.md`, `.gitignore`, `.editorconfig`, `global.json`.
`ai-engine/**` (pyproject, uv.lock, app/, tests/), `desktop/**` (6 proyek + `CyberNalar.slnx`), `design-system/tokens.json`, `assets/brand/{original,derived}/*`, `scripts/build_tokens.py`, `scripts/build_brand_assets.py`, `.github/workflows/*.yml`, `.github/dependabot.yml`, `docs/phase1-report.md`.

## 6. Files Modified
`docs/00-phase0-report.md`, `docs/02-arsitektur.md`, `docs/08-desain-ui-ux.md`, `docs/11-risiko.md` (T1, T2 ditutup), `docs/12-roadmap-dan-checklist.md`, `docs/13-keputusan-terbuka.md` (D2, D4, D10), `docs/adr/0001`, `docs/adr/0010`.

## 7. Next
1. ~~Push ke `main` → CI hijau → commit lock file~~ ✅ (`8dd0057`, `a47fe92`).
2. Jalankan aplikasi di T470 (Windows): unduh artefak `cybernalar-desktop-win-x64-dev-unsigned` dari run `build-windows`, atau build dari source; set `CYBERNALAR_ENGINE_PYTHON`/`CYBERNALAR_ENGINE_DIR` agar engine dapat dijalankan.
3. **Phase 2:** Penugasan + otorisasi (UI + SQLite), importer SARIF 2.1.0 dengan fixture nyata, normalisasi, tabel Temuan, audit log berantai hash.
