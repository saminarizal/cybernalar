# CyberNalar — Laporan Phase 0 (Project Planning)

> Tanggal: 2026-12-19 · Status: **Selesai · Phase 1 dimulai 2026-12-19** (D2, D4, D10 diputuskan; keputusan lain masih terbuka).

## 1. Executive Summary
CyberNalar (*Keamanan Siber yang Bernalar*) layak dibangun sebagai aplikasi desktop local-first untuk **triase dan validasi temuan keamanan aplikasi yang diimpor dari alat yang sudah ada**, dengan hipotesis AI yang dapat dijelaskan dari model tesis **XAI-VD** (SHAP/LIME) dan keputusan akhir di tangan manusia. Stack mengikuti CiteNalar. Tiga temuan yang mengubah rencana: (1) **.NET MAUI 10 habis dukungan 11 Mei 2027**, sehingga versi .NET perlu diputuskan sekarang (D4); (2) **NVD sejak 15 April 2026 tidak lagi memperkaya sebagian besar CVE**, sehingga prioritisasi tidak boleh bergantung pada skor NVD; (3) **penyaringan false positive SAST berbasis LLM sudah menjadi topik ramai (2025–2026)**, sehingga kontribusi tesis harus dipersempit ke model lokal yang dapat dijelaskan dan diuji kesetiaan penjelasannya.

## 2. Keputusan pengguna (2026-12-19)
| Topik | Keputusan |
|---|---|
| Stack | Sama dengan CiteNalar (.NET MAUI Blazor Hybrid + MudBlazor + Python FastAPI lokal) |
| Sumber temuan | **Hanya impor** hasil alat (SARIF, Semgrep, ZAP, Trivy, dll.); tanpa pemindaian |
| Riset | Mendukung tesis **XAI-VD** |
| Langkah pertama | Dokumen perencanaan Phase 0, tanpa kode |

## 3. Product Scope (v1)
Penugasan + otorisasi · impor dan normalisasi · dedup dan korelasi · pengayaan luring (CWE, KEV, EPSS, OSV) · hipotesis XAI-VD + SHAP/LIME + abstain · validasi manusia + audit · prioritisasi transparan · laporan PDF/HTML/JSON + ekspor SARIF · Lab riset. Detail: 01.

## 4. MVP Scope
| Masuk MVP | Ditunda |
|---|---|
| Windows x64 (uji T470); macOS arm64 via CI | Windows ARM64, macOS Intel |
| SARIF 2.1.0, Semgrep/Opengrep, Bandit, Trivy, Gitleaks, ZAP | Burp, Nessus, OpenVAS, VEX |
| KEV + EPSS + CWE luring | OSV, CVSS v4 lengkap |
| XAI-VD + SHAP/LIME, validasi manusia | Narasi LLM lokal (*Should*) |
| Laporan PDF/JSON + SARIF | Templat kustom, multi-pengguna |
| Lab: B0–B2, M1, L1 | Studi pengguna penuh |

## 5. Proposed Architecture
Desktop .NET (Clean Architecture) ↔ HTTP loopback + token ↔ engine Python (importer, korelasi, pengayaan, XAI-VD, Lab). `app.db` milik .NET, `engine.db` + artefak milik Python. Detail: 02, ADR-0001, 0010.

## 6. Technology Compatibility (ringkas)
✅ .NET 10 LTS (s.d. 14 Nov 2028) · ⚠ **MAUI 10 berakhir 11 Mei 2027** · ✅ .NET 11 rilis 10 Nov 2026 (STS); MAUI 11 memakai CoreCLR sebagai runtime default · ✅ MudBlazor 9.x mendukung .NET 11 · ✅ SARIF 2.1.0 · ✅ ZAP: templat SARIF/JSON/XML · ✅ Semgrep CE engine LGPL-2.1 (aturan: Semgrep Rules License, tidak dibundel) · ✅ KEV CC0.

## 7. External Data Feasibility
GO: CISA KEV, EPSS (model v5 menurut FIRST, cek ulang), CWE, CVE List. GO-KONDISIONAL: OSV. TERBATAS: NVD (enrichment berbasis risiko sejak April 2026). Program CVE: kontrak dinegosiasi ulang awal 2026, didanai. Detail: 10.

## 8. Estimated Resource Requirements
- Waktu: ±25–32 minggu kalender (1 pengembang, ±20 jam/minggu) — 12.
- Perangkat: T470 untuk dev dan inferensi CPU; Mac Apple Silicon pinjaman untuk uji.
- Manusia: 2 anotator bila subset proyek nyata dipakai (09 §4).

## 9. Estimated Operational Costs
Minimum: 0 USD tambahan bila repo publik, Windows unsigned (seperti rilis awal CiteNalar), tanpa domain baru. Tambahan opsional: domain `.org`, Apple Developer Program (bila belum dimiliki dari CiteNalar), LLM API untuk baseline L2.

## 10. Research Feasibility
Masalah valid dan aktual. Pembanding 2025–2026: ZeroFalse, Sifting the Noise, SAST-Genius, QASecClaw, STAF, tesis TU Delft 2026. Usulan inti: **N1** (model kecil lokal dapat dijelaskan vs LLM-judge) + **N2** (kesetiaan dan stabilitas penjelasan). Dataset awal: OWASP Benchmark Java v1.2 (±2.740 kasus berlabel). Detail: 09.

## 11. Security Risks (top)
Berkas impor berbahaya · kebocoran kode/temuan · rahasia polos dari Gitleaks · supply chain dependensi/Action · penyalahgunaan tanpa otorisasi. Detail: 07, ADR-0009.

## 12. Technical Risks (top)
EOS MAUI 10 · spesifikasi XAI-VD belum diketahui · SHAP lambat di CPU · variasi skema alat · akses Mac. Detail: 11.

## 13. Blockers
| ID | Blocker | Butuh |
|---|---|---|
| B1 | ~~Logo resmi belum diterima~~ → **Selesai** 2026-12-19 (4 PNG) | — |
| B2 | Spesifikasi model XAI-VD | Ringkasan metode/artefak (D3) — memblokir Phase 5 |
| B3 | ~~Versi .NET~~ → **Selesai**: .NET 11 (D4) | — |
| B4 | Kebaruan riset | SLR + pembimbing (D11) |

## 14. User Decisions
D1–D12 di 13. D2, D4, D10 ✅ (2026-12-19); lainnya ⏳.

## 15. Development Roadmap
Phase 1 (2 mgg) → 2 (3–4) → 3 (3) → 4 (2–3) → 5 (5–6) ∥ 6 (4–6) → 7 (2–3) → 8 (2–3) → 9 (2). Detail: 12.

---

## Laporan Phase 0
- **Completed tasks:** visi dan ruang lingkup, arsitektur, model data dan status, importer, AI/XAI, prioritisasi, keamanan dan privasi, UI/UX, rencana riset, sumber data eksternal, risiko, roadmap, keputusan terbuka, 10 ADR.
- **Files created:** `docs/00-phase0-report.md`, `docs/01…13-*.md`, `docs/adr/0001…0010-*.md`, `docs/README.md`.
- **Files modified:** — (belum ada repo/kode).
- **Test results:** tidak ada (belum ada kode). Fakta eksternal diverifikasi terhadap sumber per 2026-12-19 (10 §5).
- **Known issues / ❓:** lisensi data EPSS dan CWE; kompatibilitas MudBlazor .NET 11; skema Burp XML; status OWASP Benchmark Python; ketersediaan domain; enkripsi DB di MAUI.
- **Decisions made:** Accepted — ADR-0001, 0002. Proposed — ADR-0003 s.d. 0010.
- **Update 2026-12-19 (2):** D2 (repo `saminarizal/cybernalar`), D4 (.NET 11), D10 (logo) diputuskan; Phase 1 dimulai.
- **Next phase:** Phase 1 — Project Initialization, setelah D1–D12 (minimal D2, D4, D10) diputuskan dan Anda menyatakan "mulai".
