# 03 — Software Design Document

> Versi 0.2.0 · Dokumen desain rinci awal: SDD di artefak Claude Docs (20 Des 2026), [docs/02](../02-arsitektur.md), [architecture/desktop-code.md](../architecture/desktop-code.md). Dokumen ini memperbarui gambaran desain sesuai kode di tag `v0.2.0`.

## 1. Prinsip desain
1. **Bukti dulu.** Setiap temuan, keputusan, dan laporan dapat ditelusuri ke berkas sumber ber-hash.
2. **Dua sumbu status.** Hipotesis AI dan keputusan manusia disimpan di tabel berbeda. Tidak ada jalur kode dari analisis AI ke `validation_decisions` (ADR-0004, ADR-0021).
3. **Satu penulis basis data.** Hanya proses .NET yang menulis SQLite. Engine Python tidak memegang basis data workspace (ADR-0012).
4. **Engine tanpa status bisnis.** Engine mengurai, menganalisis, mengindeks, dan menghitung, lalu mengembalikan hasil. .NET memutuskan apa yang disimpan.
5. **Masukan tidak tepercaya.** Laporan alat, kode, dan keluaran model diperlakukan sebagai data, bukan instruksi (ADR-0009).
6. **Lokal secara bawaan.** Semua jalur jaringan keluar memerlukan persetujuan eksplisit (ADR-0005, ADR-0013).

## 2. Dekomposisi
### 2.1 .NET (C#, .NET 10, Clean Architecture)
| Proyek | Tanggung jawab | Modul |
|---|---|---|
| `CyberNalar.Domain` | Entitas, nilai, aturan bisnis tanpa ketergantungan | Ai, Assessments, Assets, Audit, Authorizations, Common, Findings, Imports, Projects, Remediation, Reports, Scopes, Workspaces |
| `CyberNalar.Application` | Use case, port (antarmuka), model baca | Abstractions, Ai, Engine, Imports, Persistence, ReadModels, Remediation, Reports, Services |
| `CyberNalar.Infrastructure` | Implementasi port: SQLite, berkas, engine, renderer laporan | Engine, Events, Files, Maintenance, Paths, Persistence, Preferences, Reports, Time |
| `CyberNalar.Desktop` | Avalonia UI, MVVM (CommunityToolkit.Mvvm), hosting, tema | Assets, Controls, Hosting, Services, Styles, Theming, ViewModels, Views |

Arah ketergantungan: Desktop → Application → Domain; Infrastructure → Application → Domain. Komposisi dilakukan di Desktop/Hosting dengan DI Microsoft.Extensions, dan graf DI divalidasi saat aplikasi mulai.

### 2.2 Engine (Python 3.12, FastAPI)
| Paket | Tanggung jawab |
|---|---|
| `app/core` | Token sesi, middleware otorisasi dan Host, watchdog proses induk, kode masalah (RFC 9457), path workspace |
| `app/api/v1` | Router: system, capabilities, workspace, jobs, tools, ai |
| `app/importers` | 22 importer, pemuat aman JSON, JSON Lines, dan XML, normalisasi, sidik jari, korelasi |
| `app/jobs` | Penyimpan job, job impor, job AI |
| `app/ai` | Prompt berpagar, penyedia model, redaksi privasi, skema keluaran, grounding |
| `app/kb` | Sumber, ingest, chunking, indeks BM25, vektor rapat, dan RRF |
| `app/prioritization` | Kriteria, TOPSIS (bobot sama atau entropi), prio-v1, sensitivitas |
| `app/tools` | Katalog alat keamanan dan deteksi versi tanpa menjalankan pemindaian |
| `lab/` | Kerangka eksperimen A–D (di luar paket rilis) |

## 3. Desain modul utama
### 3.1 Impor
1. Desktop menyalin berkas ke workspace, menghitung SHA-256, lalu memeriksa otorisasi dan cakupan asesmen.
2. Desktop mengirim job `import.parse` ke engine (path, format atau `auto`, root proyek).
3. Engine mendeteksi format, mengurai dengan batas ukuran, menormalkan ke `candidateFinding` (keparahan asli tetap disimpan), menyamarkan rahasia, lalu menghitung sidik jari.
4. Desktop menyimpan hasil mentah (append-only), menggabungkan duplikat berdasarkan sidik jari, mengkarantina hasil di luar cakupan, dan mencatat audit.
5. Bila satu berkas gagal, tidak ada temuan dari berkas itu yang tersimpan.

### 3.2 Validasi
`ValidationService` menerapkan `ValidationPolicy`: alasan wajib, bukti untuk status tertentu, penolakan bukti yang integritasnya gagal, dan penolakan "Fix verified" langsung bila masih ada item remediasi terbuka. Keputusan bersifat append-only beserta riwayatnya.

### 3.3 Analisis AI
`AiAnalysisService.PrepareAsync` memeriksa mode offline, persetujuan, dan kredensial, lalu menyusun `FindingInput` (bukti E1…En). Engine mengambil rujukan KB (R1…Rk), membangun prompt berpagar nonce, memanggil penyedia, memvalidasi JSON terhadap skema (satu kali perbaikan), menjalankan `Grounder`, lalu mengembalikan hasil. `AiRepository` menyimpan versi baru beserta hasil grounding. Rincian: [09](09-model-ai.md).

### 3.4 Prioritas
Desktop mengirim temuan terkonfirmasi beserta kriteria ke `POST /v1/prioritize`. Kriterianya: keparahan teknis, bukti eksploitasi, kekritisan aset (1–5), dan keyakinan bukti, ditambah hipotesis AI bila dipilih. Engine mengembalikan skor TOPSIS 0–1, peringkat, kontribusi per kriteria, dan hasil sensitivitas (Kendall tau, rank reversal). Desktop menyimpan ke `priority_rankings` dan `priority_ranking_items` (ADR-0022).

### 3.5 Remediasi
Status: Open, Reopened, In progress, Pending verification, Resolved, Accepted risk. Transisi diatur `RemediationWorkflow`. Resolved hanya lewat verifikasi dengan bukti per temuan dan persetujuan analis, dan trigger SQLite menolak Resolved tanpa verifikasi (ADR-0024).

### 3.6 Laporan
`ReportBuilder` membekukan isi menjadi dokumen berversi dengan SHA-256. Renderer PDF (SkiaSharp), DOCX (Open XML SDK), JSON, dan CSV membaca isi beku, bukan data hidup. Penyamaran rahasia dan path lokal diterapkan saat pembekuan (ADR-0023).

### 3.7 Workspace dan pemeliharaan
SQLite WAL dengan foreign key. Migrasi tertanam diverifikasi checksum saat dibuka, dengan cadangan sebelum migrasi. Cadangan memakai SQLite online backup, opsional AES-256-GCM (PBKDF2-SHA256). Log audit berantai hash dapat diverifikasi.

## 4. Keputusan desain
Daftar lengkap ada di [docs/adr](../adr/). Keputusan yang diterapkan di 0.2.0:

- Berstatus Accepted: 0002, 0010, 0011, 0012, 0013, 0016, 0020, 0021, 0022, 0023, 0001 (sebagian, digantikan 0011 untuk UI), 0008 (revisi Avalonia), 0015 (diterima, tetapi baru sebagian diterapkan: kredensial hanya disimpan di memori sesi), dan 0018 (bagian prioritas direvisi 0022).
- Sudah diterapkan, tetapi berkasnya masih berstatus Proposed: 0003 (SARIF kanonik), 0004 (pemisahan terverifikasi dan hipotesis), 0005 (local-first), 0006 (direvisi 0021), 0007 (direvisi 0022), 0009 (masukan tidak tepercaya).
- Tanpa baris status di berkasnya: 0019 (adaptor impor) dan 0024 (alur remediasi). Keduanya diterapkan.
- Tidak berlaku: 0014 (Chroma, digantikan 0020), 0017 (Python 3.13, tidak sesuai implementasi 3.12; AUD-08).

## 5. Penyimpangan desain yang diketahui
- Prinsip 3 di docs/01 (atribusi SHAP/LIME wajib) belum diimplementasikan. Penjelasan diberikan oleh analisis LLM berbasis bukti (ADR-0021).
- Kredensial penyedia jarak jauh hanya disimpan di memori sesi, belum di keychain OS.
- Penyimpangan tata letak dari Figma tercatat di [docs/reporting-remediation-report.md](../reporting-remediation-report.md) §4 dan [docs/desktop-report.md](../desktop-report.md).
