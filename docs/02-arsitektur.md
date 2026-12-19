# 02 — Arsitektur yang Diusulkan

> Status: Draft Phase 0 · mengikuti pola CiteNalar (ADR-0001)

## 1. Gambaran umum
```mermaid
flowchart LR
  subgraph Desktop[".NET (MAUI Blazor Hybrid + MudBlazor)"]
    UI[UI Blazor] --> APP[Application layer<br/>use case, validasi, audit]
    APP --> DOM[Domain<br/>Finding, Evidence, Hypothesis, Validation]
    APP --> INF[Infrastructure<br/>app.db SQLite, secure storage, laporan]
  end
  subgraph Engine["Python AI Engine (FastAPI, lokal)"]
    IMP[Importer & parser<br/>SARIF, tool adapters]
    COR[Normalisasi, dedup, korelasi]
    ENR[Pengayaan luring<br/>CWE, KEV, EPSS, OSV]
    XVD[Model XAI-VD<br/>+ SHAP/LIME]
    LAB[Lab eksperimen]
    IMP --> COR --> ENR --> XVD
  end
  INF <-- "HTTP loopback 127.0.0.1<br/>token per sesi" --> Engine
  Engine --> EDB[(engine.db + artefak model)]
  PACKS[(Paket data intel<br/>snapshot bertanda tangan)] --> ENR
```

## 2. Lapisan desktop (.NET, Clean Architecture)
| Proyek | Tanggung jawab |
|---|---|
| `CyberNalar.Domain` | Entitas dan aturan status (tanpa dependensi luar) |
| `CyberNalar.Application` | Use case: impor, validasi, prioritisasi, laporan; aturan "hanya manusia yang mengonfirmasi" |
| `CyberNalar.Infrastructure` | SQLite (`app.db`), OS secure storage, generator laporan, klien engine |
| `CyberNalar.UI` | Halaman Blazor + komponen MudBlazor, i18n ID/EN |
| `CyberNalar.App` | Host MAUI (Windows/Mac Catalyst), siklus hidup engine |
| `CyberNalar.Tests.*` | Unit, integrasi, dan uji UI (bUnit) |

## 3. AI Engine (Python)
- FastAPI hanya mendengarkan `127.0.0.1` pada port acak; token per sesi dibuat engine dan dikirim dalam baris handshake stdout ke proses induk; pemeriksaan header `Host` (ADR-0010, pola yang sama dengan CiteNalar).
- Parser berjalan dalam proses terpisah (worker) dengan batas memori/waktu agar berkas impor berbahaya tidak menjatuhkan engine (ADR-0009).
- Model XAI-VD dimuat dari artefak lokal yang diverifikasi SHA-256.

## 4. Modul dan antarmuka plug-in
| Modul | Antarmuka | Contoh implementasi v1 |
|---|---|---|
| Importer | `detect(file) -> confidence`, `parse(file) -> RawFinding[]` | `sarif21`, `semgrep_json`, `bandit_json`, `trivy_json`, `gitleaks_json`, `zap_traditional` |
| Normalizer | `RawFinding -> Finding` | Pemetaan severity, CWE, lokasi |
| Correlator | `Finding[] -> Cluster[]` | Lokasi + CWE + fingerprint |
| Enricher | `Finding -> Enrichment[]` | `cwe`, `kev`, `epss`, `osv` |
| Hypothesis model | `Finding + context -> Hypothesis` (wajib ada penjelasan) | `xaivd`, `rule_baseline`, `llm_judge_local` (Lab saja) |
| Explainer | `model, input -> Attribution` | `shap`, `lime` |
| Reporter | `Assessment -> file` | PDF, HTML, JSON, SARIF |

Kontrak plug-in diberi versi (`plugin_api: 1`). Plug-in pihak ketiga **tidak** didukung di v1 (risiko supply chain).

## 5. Penyimpanan data
| Store | Pemilik | Isi |
|---|---|---|
| `app.db` (SQLite) | .NET | Penugasan, temuan ternormalisasi, validasi, audit log, pengaturan |
| `engine.db` (SQLite) | Python | Cache parsing, fitur model, hasil Lab |
| `artifacts/` | Python | Model, paket intel, berkas impor asli (salinan hanya-baca + hash) |
| OS secure storage | .NET | Kunci API opsional (mis. NVD), tidak pernah di DB/log |

## 6. Alur utama
1. Pengguna membuat **Penugasan** + catatan otorisasi.
2. Pengguna mengimpor berkas → engine mendeteksi format, mem-parse, menormalkan.
3. Korelasi dan deduplikasi → kluster temuan.
4. Pengayaan luring (CWE/KEV/EPSS).
5. Model XAI-VD membuat **hipotesis** (atau *abstain*) + atribusi SHAP/LIME.
6. Analis memvalidasi; alasan wajib; tercatat di audit log.
7. Skor prioritas dihitung transparan → antrean remediasi.
8. Laporan dibuat dengan bagian "Terverifikasi" dan "Hipotesis AI" yang terpisah.

## 7. Lintas platform
| Target | Status |
|---|---|
| Windows 10/11 x64 | Target utama, diuji di ThinkPad T470 |
| macOS 14+ Apple Silicon | Build via CI; uji di perangkat pinjaman (sama seperti CiteNalar). Minimum Mac Catalyst 17.0 = macOS 14 |
| macOS Intel, Windows ARM64, Linux | Tidak didukung di v1 |

## 8. Hubungan dengan CiteNalar
Yang dipakai ulang (disalin, bukan dibagi sebagai paket, sampai D9 diputuskan): pola host engine, token loopback, secure storage, pipeline rilis GitHub Actions, design token, komponen tata letak. Yang **tidak** dipakai ulang: logika domain sitasi.
