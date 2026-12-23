# Rencana Uji QA CyberNalar

> Versi 1 · 2026-12-23 · Branch `feat/qa-evaluation` (dari `feat/reporting`) · Evaluator: Claude (penguji QA independen dari kode yang diuji; bukan peserta pengguna)

## 1. Tujuan
Menilai apakah CyberNalar memenuhi kebutuhan fungsional, keamanan, privasi, aksesibilitas, dan kinerja yang dinyatakan di
[01](../01-visi-dan-ruang-lingkup.md), [07](../07-keamanan-dan-privasi.md), [15](../15-ai-intelligence-engine.md), [17](../17-laporan-dan-remediasi.md),
dan mengevaluasi metodologi riset A–D ([16](../16-kerangka-eksperimen.md)) secara terulang.

## 2. Ruang lingkup
| Masuk | Keluar (dengan alasan) |
|---|---|
| Domain, aplikasi, infrastruktur .NET; engine Python; skema SQLite; UI Avalonia (headless); ekspor PDF/DOCX/JSON/CSV; eksperimen A–D dari rekaman | Pemindaian aktif dan eksploitasi (di luar produk, ADR-0002) |
| Skenario gagal: laporan rusak, bukti rusak/hilang, model AI tidak tersedia, respons AI tidak valid, impor terputus, basis data terkunci/rusak, ekspor gagal, jaringan putus, beban besar | Uji pembaca layar sungguhan (NVDA/VoiceOver) — butuh perangkat dan penguji manusia |
| Windows, macOS, Linux lewat GitHub Actions | Uji manual di Windows (T470) dan macOS — belum ada perangkat di lingkungan ini |
| Evaluasi heuristik (satu evaluator) dan instrumen uji usabilitas + SUS | Sesi peserta, review pakar — butuh manusia; hasil dibiarkan kosong |

## 3. Tingkat dan jenis uji
| Jenis | Alat | Lokasi |
|---|---|---|
| Unit | xUnit v3, pytest | `tests/CyberNalar.Tests/Domain`, `engines/security/tests` |
| Integrasi | SQLite sungguhan, engine rekaman (ReplayEngine) dan engine Python sungguhan | `tests/CyberNalar.Tests/Infrastructure` |
| Fungsional / end-to-end | Alur impor → validasi → AI → prioritas → remediasi → laporan, UI headless | `tests/CyberNalar.Desktop.Tests`, `ReportingRemediationTests` |
| Basis data | Migrasi, trigger, integritas, FK | `tools/db/test_schema.py`, `WorkspacePersistenceTests` |
| UI | Avalonia.Headless, tangkapan layar 3 ukuran × 2 tema | `ScreenshotTests`, `AppFlowTests` |
| Aksesibilitas | Peer otomasi Avalonia per layar; kontras WCAG 2.1 token | `AccessibilityTests`, `tools/qa/contrast.py` |
| Keamanan | Uji unit keamanan (token, host, redaksi, injeksi prompt, path), Bandit, Semgrep, masukan berbahaya | `test_security.py`, `Qa/SecurityTests.cs`, hasil pemindaian statis |
| Kinerja | Benchmark volume (.NET 2.000 temuan; engine 20.000 hasil SARIF, TOPSIS 5.000) | `Qa/PerformanceTests.cs`, `tests/test_performance.py` |
| Luring | Suite engine penuh di network namespace tanpa jaringan luar; mode luring workspace | `unshare -n`, `FailureScenarioTests` |
| Kompatibilitas OS | Matriks CI ubuntu-latest, windows-latest, xcode-27 (macOS) | `.github/workflows/*.yml` |

## 4. Kriteria masuk dan keluar
- Masuk: build bersih; dependensi terkunci (`packages.lock.json`, `uv.lock`); data uji tersedia.
- Lulus: uji dinyatakan lulus **hanya** setelah dieksekusi dan hasilnya tercatat (log CI atau JUnit/TRX). Uji yang mendeteksi cacat dibiarkan gagal di eksekusi pertama, dicatat di [defect register](defect-register.md), lalu ditandai `xfail(strict)` (pytest) atau `Explicit` (xUnit) dengan ID cacat agar CI tetap memantau tanpa menyembunyikannya.
- Keluar: semua uji wajib dieksekusi; setiap kegagalan punya entri cacat; batasan dicatat di [checklist penerimaan rilis](release-acceptance-checklist.md).

## 5. Lingkungan
| Lingkungan | Detail |
|---|---|
| Lokal (kontainer Linux x86_64) | Python 3.12 (venv engine, `uv.lock`), Bandit 1.9.4, Semgrep 1.190.0; .NET tidak dapat dibangun (NuGet diblokir) |
| CI | GitHub Actions: ubuntu-latest, windows-latest, xcode-27 (macOS); .NET 10, Python lewat uv |
| Data riset | OWASP Benchmark Python commit `f1291485…`, Bandit 1.9.4, Semgrep 1.190.0 + aturan commit `bcee624f…`; rekaman analisis `research/results/2026-12-20-qwen3-4b` |

## 6. Risiko pengujian
- Uji .NET hanya dapat dijalankan di CI; hasil per uji diambil dari ringkasan TRX di log (`tools/qa/trx_summary.py`).
- Antrean runner macOS di GitHub dapat lama; hasil macOS bisa tertinggal dari Linux/Windows.
- Evaluasi heuristik oleh satu evaluator non-manusia: temuan perlu dikonfirmasi evaluator manusia (disarankan 3–5).
- Metrik riset memakai label otomatis OWASP Benchmark dan proksi relevansi CWE, bukan penilaian pakar.
