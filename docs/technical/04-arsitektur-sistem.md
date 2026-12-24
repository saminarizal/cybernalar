# 04 — System Architecture

> Versi 0.2.0 · Diagram FigJam awal: "CyberNalar — Arsitektur Teknis" (20 Des 2026). Diagram di bawah memperbaruinya sesuai kode.

## 1. Konteks sistem
```mermaid
flowchart LR
  analyst([Analis]) --> app[CyberNalar Desktop]
  tools[[Alat keamanan pilihan pengguna<br/>Semgrep, Trivy, ZAP, ...]] -- berkas laporan --> analyst
  app -- HTTP loopback + token --> engine[Engine lokal Python]
  engine -- HTTP lokal --> ollama[(Ollama lokal)]
  engine -. hanya dengan persetujuan per proyek .-> remote[(Penyedia model jarak jauh)]
  app --> ws[(Workspace: SQLite + folder berkas)]
  kbfiles[[Berkas sumber KB yang diunduh pengguna]] --> app
```
CyberNalar tidak menghubungi aset yang dinilai. Satu-satunya koneksi keluar adalah ke penyedia model jarak jauh dan pembaruan basis pengetahuan, keduanya dimatikan dalam mode offline.

## 2. Komponen dan proses
| Komponen | Teknologi | Proses | Peran |
|---|---|---|---|
| Aplikasi desktop | C# .NET 10, Avalonia 12.2, CommunityToolkit.Mvvm | Proses utama | UI, use case, satu-satunya penulis basis data, penyusun laporan |
| Engine | Python 3.12 (CPython 3.12.13 dibundel), FastAPI, Uvicorn, Pydantic, httpx, NumPy | Proses anak | Impor, analisis AI, basis pengetahuan, prioritas, katalog alat |
| Basis data | SQLite (Microsoft.Data.Sqlite, SQLitePCLRaw e_sqlite3) WAL | Dalam proses desktop | Workspace: semua data proyek |
| Folder workspace | Sistem berkas | — | Salinan berkas impor dan bukti ber-hash, cadangan, ekspor laporan, indeks KB |
| Model AI | Ollama (bawaan `qwen3:4b`, `nomic-embed-text`) | Proses terpisah milik pengguna | Analisis dan embedding |

## 3. Siklus hidup engine (ADR-0010, ADR-0016)
1. Desktop menjalankan engine yang dibundel dengan `python -I` (variabel `PYTHON*` dan site-packages pengguna diabaikan).
2. Engine bind ke `127.0.0.1` dengan port dinamis, membuat token Bearer 256-bit, lalu mencetak handshake JSON `{"cybernalar_engine":"ready", ...}` ke stdout.
3. Desktop membaca port dan token dari handshake. Setiap permintaan membawa token, dan middleware engine menolak token salah atau header `Host` di luar daftar.
4. Watchdog engine memantau PID induk dan berhenti bila aplikasi berhenti. Desktop dapat meminta `POST /v1/system/shutdown`.
5. Status engine tampil di sidebar ("Local engine running 127.0.0.1 · v0.4.0").

## 4. Batas kepercayaan
| Batas | Ancaman | Kontrol |
|---|---|---|
| Berkas laporan → engine | Berkas berbahaya (XXE, bom ukuran, symlink, prompt injection) | Pemuat aman (entitas, DTD, dan referensi eksternal ditolak), batas ukuran, penolakan symlink, pagar nonce untuk data di prompt |
| Desktop ↔ engine | Proses lokal lain memanggil engine | Loopback saja, token sesi, pemeriksaan Host |
| Engine → model | Kebocoran data ke jarak jauh | Klasifikasi lokalitas, persetujuan per proyek, mode offline, redaksi `standard`/`strict`, `trust_env=False`, redirect tidak diikuti |
| Keluaran model → aplikasi | Halusinasi, instruksi tersisip | Validasi skema, `Grounder`, label hanya bila didukung bukti, AI tidak menulis validasi |
| Workspace di disk | Akses berkas oleh pihak lain | Izin folder untuk akun pengguna; **tanpa enkripsi saat disimpan** (AUD-07); cadangan opsional terenkripsi |
| Paket rilis → pengguna | Paket palsu | SHA256SUMS, SBOM, atestasi Sigstore; **belum ada tanda tangan kode** (AUD-01) |

## 5. Alur data utama
```mermaid
sequenceDiagram
  participant A as Analis
  participant D as Desktop (.NET)
  participant E as Engine (Python)
  participant M as Ollama
  A->>D: Impor berkas laporan
  D->>D: Salin ke workspace, SHA-256, cek otorisasi dan cakupan
  D->>E: POST /v1/jobs import.parse
  E-->>D: candidateFinding[] (dinormalkan, disamarkan, sidik jari)
  D->>D: Simpan hasil mentah, gabung duplikat, karantina di luar cakupan, audit
  A->>D: Minta analisis AI
  D->>E: POST /v1/jobs ai.finding_analysis (bukti E1..En)
  E->>E: Ambil rujukan KB R1..Rk, prompt berpagar, redaksi
  E->>M: /api/chat (format = skema JSON)
  M-->>E: JSON
  E->>E: Validasi skema, Grounder
  E-->>D: Analisis + hasil grounding
  D->>D: Simpan versi analisis (tidak menyentuh validasi)
  A->>D: Keputusan validasi dengan alasan
  D->>E: POST /v1/prioritize
  E-->>D: Skor TOPSIS, peringkat, sensitivitas
  A->>D: Remediasi, laporan beku, ekspor
```

## 6. Deployment
| Target | Paket | Isi |
|---|---|---|
| Windows x64 | Installer Inno Setup per pengguna (`%LOCALAPPDATA%\Programs\CyberNalar`) | .NET self-contained, engine dan CPython dibundel, THIRD-PARTY-NOTICES |
| macOS arm64 | DMG berisi `CyberNalar.app` (tanda tangan ad-hoc) | Sama |
| Linux | Tidak ada paket rilis | Build dan uji di CI saja |

Pembuatan paket: [docs/release/README.md](../release/README.md). Situs resmi dibangun dari `website/` dan di-deploy ke Cloudflare Pages.

## 7. Skalabilitas dan batas
Satu pengguna, satu workspace terbuka. Kinerja yang terukur ada di [docs/qa/performance-benchmark-report.md](../qa/performance-benchmark-report.md). Analisis AI adalah bagian terlambat: median 152–227 s per temuan dengan qwen3:4b di CPU 4 vCPU.
