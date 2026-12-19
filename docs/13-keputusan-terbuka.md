# 13 — Keputusan yang Dibutuhkan (D1–D12)

> Sudah diputuskan 2026-12-19 (pesan pertama): stack sama dengan CiteNalar (ADR-0001), hanya impor hasil pemindaian (ADR-0002), terkait tesis XAI-VD, Phase 0 berupa dokumen perencanaan saja.

| ID | Keputusan | Usulan | Status |
|---|---|---|---|
| D1 | Nama dan merek "CyberNalar": cek PDKI/DJKI; domain (mis. `cybernalar.org`, ketersediaan belum dicek ❓) | Cek sebelum branding publik | ⏳ |
| D2 | Repo dan lisensi | Repo `saminarizal/cybernalar` (diberikan pengguna 2026-12-19); lisensi Apache-2.0 sesuai usulan | ✅ 2026-12-19 |
| D3 | Spesifikasi model XAI-VD: jenis model, bahasa pemrograman, dataset + lisensi, format artefak, metode SHAP/LIME yang dipakai | Kirim ringkasan bab metode atau artefak model | ⏳ **pemblokir Phase 5** |
| D4 | Versi .NET | **.NET 11 + MAUI 11** (MAUI 10 habis dukungan 11 Mei 2027). MudBlazor 9.x mendukung .NET 11 penuh | ✅ 2026-12-19 |
| D5 | Importer MVP | SARIF generik, Semgrep/Opengrep, Bandit, Trivy, Gitleaks, ZAP; Burp ditunda | ⏳ |
| D6 | Narasi LLM lokal (Ollama) | *Should*, opt-in, tidak pernah menentukan label | ⏳ |
| D7 | Data intel | Snapshot luring + pembaruan opt-in; cek syarat EPSS/CWE di Phase 1 | ⏳ |
| D8 | Akses kode sumber lokal untuk konteks model | Opt-in per Engagement, hanya baca, path di dalam root yang dideklarasikan | ⏳ |
| D9 | Berbagi kode dengan CiteNalar | Salin pola (host engine, secure storage, CI) sekarang; paket bersama dipertimbangkan setelah keduanya stabil | ⏳ |
| D10 | Logo resmi | Diterima 2026-12-19: 4 PNG (logo horizontal gelap/terang 2600×1200, ikon aplikasi gelap/terang 2000×2000). Belum ada SVG | ✅ (SVG opsional) |
| D11 | Kontribusi riset | N1 + N2 inti, N3 pelengkap, N4 opsional — konfirmasi pembimbing setelah SLR | ⏳ **gerbang sebelum Lab dibekukan** |
| D12 | Kapasitas | Berapa jam/minggu untuk CyberNalar vs CiteNalar vs naskah tesis | ⏳ |
