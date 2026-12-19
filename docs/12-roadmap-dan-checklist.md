# 12 — Roadmap dan Checklist Implementasi

> Status: Draft Phase 0 · estimasi untuk 1 pengembang ±20 jam/minggu; **bukan janji**, ditinjau ulang tiap akhir fase

## 1. Fase
| Fase | Isi | Estimasi | Gerbang keluar |
|---|---|---|---|
| 0 | Perencanaan (dokumen ini) | selesai draf | D1–D12 diputuskan |
| 1 | Inisialisasi: repo, solution .NET + engine Python, host engine + token, CI ber-pin SHA, design token, logo resmi, verifikasi item ❓ | 2 mgg | App kosong berjalan di T470; CI hijau |
| 2 | Engagement + otorisasi; importer SARIF 2.1.0; normalisasi; tabel Temuan; audit log | 3–4 mgg | Impor SARIF nyata dari 2 alat; uji invarian 03 §5 |
| 3 | Adaptor Semgrep/Opengrep, Bandit, Trivy, Gitleaks, ZAP; dedup + korelasi | 3 mgg | Fixture nyata per alat; redaksi rahasia teruji |
| 4 | Paket intel luring (KEV, EPSS, CWE) + prioritisasi `prio-v1` | 2–3 mgg | Umur data tampil; "Mengapa di posisi ini?" |
| 5 | Plug-in XAI-VD + SHAP/LIME + abstain; panel Detail temuan; validasi manusia | 5–6 mgg | Hipotesis hanya tampil dengan atribusi; aturan "hanya manusia mengonfirmasi" teruji |
| 6 | Lab: dataset OWASP Benchmark, baseline B0–B2, M1, L1; ekspor eksperimen | 4–6 mgg (paralel dg 5) | Satu eksperimen penuh dapat direproduksi dari paket ekspor |
| 7 | Laporan PDF/HTML/JSON + ekspor SARIF; Manual | 2–3 mgg | Laporan memisahkan Terverifikasi vs Hipotesis AI |
| 8 | Packaging Windows/macOS, SBOM, checksum, pre-release | 2–3 mgg | Diuji di T470 sebelum rilis |
| 9 | Stabilisasi, dokumen DJKI (bila diinginkan), rilis | 2 mgg | — |

Total kasar: ±25–32 minggu kalender.

## 2. Checklist Phase 0
- [x] Visi, ruang lingkup, MVP, non-goals (01)
- [x] Arsitektur dan modul (02)
- [x] Model data dan taksonomi status (03)
- [x] Kelayakan format impor (04)
- [x] Desain AI/XAI (05) dan prioritisasi (06)
- [x] Keamanan dan privasi (07)
- [x] UI/UX (08) — menunggu logo
- [x] Rencana riset (09) — menunggu pembimbing
- [x] Sumber data eksternal (10), risiko (11)
- [x] ADR-0001–0010
- [~] Keputusan D1–D12 (13): D2, D4, D10 ✅; lainnya ⏳
- [x] Mulai Phase 1 (2026-12-19) — lihat [phase1-report.md](phase1-report.md)
