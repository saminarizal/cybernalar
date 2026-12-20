# 15 — AI Intelligence Engine

> Status: Implementasi awal (2026-12-20, branch `feat/ai-engine`, kontrak IPC 1.2, engine 0.3.0). Keputusan: [ADR-0020](adr/0020-basis-pengetahuan-rag-numpy.md), [ADR-0021](adr/0021-analisis-llm-berbasis-bukti-dan-tinjauan-manusia.md), [ADR-0022](adr/0022-prioritisasi-topsis-di-engine.md). Hasil eksperimen: [16 — Kerangka eksperimen](16-kerangka-eksperimen.md).

Dokumen ini adalah dokumentasi model dan komponen AI: apa yang dikerjakan setiap bagian, data apa yang masuk dan keluar, aturan yang dipaksakan kode, cara mengukur sumber daya, dan batasannya. Semua yang tertulis di sini ada di kode dan diuji; yang belum dibangun disebut "belum".

## 1. Prinsip yang dipaksakan kode

| Prinsip | Di mana dipaksakan |
|---|---|
| AI tidak pernah mengubah status validasi atau mengonfirmasi kerentanan | Tidak ada jalur kode dari analisis AI ke `validation_decisions`; tes `.NET` `Finding_analysis_is_versioned_with_references_and_never_changes_validation` dan `Review_is_audited_needs_notes_for_rejection_and_keeps_validation` |
| Setiap analisis memisahkan bukti teramati, inferensi model, rujukan, informasi yang hilang, dan keterbatasan | Skema keluaran `FindingAnalysis` (Pydantic, `app/ai/schemas.py`), diperiksa ulang oleh `Grounder` |
| Kode, dokumen, dan keluaran alat adalah data tak tepercaya | Pagar `<<<UNTRUSTED-{nonce} …>>>` dengan nonce per permintaan; string pagar dihapus dari data; instruksi sistem melarang mengikuti perintah di dalam data (`app/ai/prompts.py`) |
| Lokal secara default | Hanya Ollama di loopback dengan model non-`cloud` yang dihitung lokal; selain itu jarak jauh (`classify_locality`, `AiLocalityRule.Classify`, keduanya diuji sama) |
| Jarak jauh hanya dengan persetujuan | Engine menolak (`consent_required`) tanpa persetujuan valid; trigger SQLite `trg_remote_model_needs_consent`; mode luring workspace memblokir di layanan .NET |
| Rahasia tidak pernah tersimpan plaintext | Kunci API hanya di `ISecretStore` (implementasi sesi, di memori) dan dikirim ke engine lewat header `X-CN-Provider-Credential`, tidak masuk payload job, log, atau basis data |
| Hipotesis tanpa dasar bukti tidak ditampilkan sebagai label | .NET menyimpan `label` hanya bila grounding menyatakan hipotesis didukung bukti valid; jika tidak, label `NULL` dan metode penjelasan `none` |
| Manusia memegang keputusan akhir | Tinjauan analis atas analisis (terima/tolak/perlu revisi, catatan wajib ≥10 karakter untuk tolak/revisi, konfirmasi per butir), keputusan validasi mencatat `ai_analysis_seen_id` |

## 2. Arsitektur

```
Desktop (Avalonia)                    Engine Python (loopback + token)
 AiAnalysisService ──job ai.*────────▶ app/ai/analysis.py
   PrepareAsync: mode luring,           ├─ prompts.build (pagar data, versi prompt)
   persetujuan, kredensial              ├─ privacy.redact (local/standard/strict)
 KnowledgeBaseService ─job kb.*──────▶ app/kb (ingest, chunk, index, search)
 PrioritizationService ─POST /v1/prioritize▶ app/prioritization (TOPSIS, prio-v1)
 AiRepository (SQLite, append-only)    ├─ providers (Ollama, OpenAI-compatible, 9Router)
                                       └─ grounding.Grounder (validasi id, dukungan teks)
```

Job baru (kontrak 1.2, aditif): `ai.finding_analysis`, `ai.correlation_review`, `ai.assessment_summary`, `kb.ingest`, `kb.index`. Endpoint sinkron: `POST /v1/ai/providers/test`, `POST /v1/ai/providers/models`, `GET /v1/kb`, `POST /v1/kb/search`, `POST /v1/prioritize`. `ai.analyze` tetap dicadangkan untuk plug-in klasifikator XAI-VD; `ai.narrate` digantikan dan menjawab 501. Kode masalah baru: `consent_required`, `model_output_invalid`.

## 3. Penyedia model

| Penyedia | Endpoint | Keluaran terstruktur | Lokalitas |
|---|---|---|---|
| Ollama | `/api/tags`, `/api/ps`, `/api/chat`, `/api/embed` | `format` = skema JSON (tanpa `$ref`), `options` {temperature, seed, num_ctx}, `think` opsional | Lokal bila host loopback dan model bukan `*-cloud`/`:cloud` |
| OpenAI-compatible | `/models`, `/chat/completions`, `/embeddings` | `response_format: json_schema`; jatuh ke `json_object` bila server menjawab 400 | Selalu jarak jauh |
| 9Router (gateway milik pengguna) | sama dengan OpenAI-compatible | sama | Selalu jarak jauh |

Perilaku umum: `httpx` dengan `trust_env=False` (proksi sistem tidak dipakai diam-diam), redirect tidak diikuti, respons dibatasi 2 MiB, batas waktu per penyedia (bawaan 300 detik) → `timeout` (504); 401/403/404/≥400 → `model_unavailable` (503). Satu percobaan perbaikan bila JSON tidak valid; bila tetap gagal, analisis disimpan berstatus `failed` dengan `model_output_invalid` dan potongan keluaran (bukan label).

Bawaan aplikasi: `qwen3:4b` (Apache-2.0) dengan `think=false` dan `num_ctx` 8192, embedding `nomic-embed-text` (Apache-2.0). `num_ctx` diset eksplisit karena konteks bawaan Ollama dapat memotong prompt tanpa galat. Qwen2.5-3B tidak dijadikan bawaan karena berlisensi riset Qwen (7B berlisensi Apache-2.0).

Pemilihan model, deteksi ketersediaan (`/api/tags`, `/models`), dan uji koneksi (latensi, model tersedia, model embedding tersedia) ada di layar **22 · Model AI**.

## 4. Analisis keamanan

### 4.1 Masukan
`FindingInput`: metadata temuan (judul, severity, CWE, alat, lokasi), hingga 20 item bukti berjenis `scanner_result`, `code_snippet`, `http_exchange`, `analyst_note`, `related_result`, `dependency`, masing-masing dengan id `E1…En`. Rujukan basis pengetahuan diberi id `R1…Rk` (bawaan k = 4). Dalam korelasi, temuan diberi id `F1`, `F2`.

### 4.2 Tugas dan skema keluaran
| Tugas | Bagian keluaran |
|---|---|
| `finding_analysis` | `summary`, `observed_evidence[{evidence_id, statement}]`, `inferences[{statement, confidence, based_on}]`, `assessment{hypothesis, rationale, based_on}`, `cwe_suggestions[{cwe_id, rationale, based_on}]`, `remediation[{step, based_on}]`, `references_used`, `missing_information`, `limitations` |
| `correlation_review` | hubungan dua temuan (duplikat/berkaitan/tidak) dengan dasar bukti, informasi yang hilang, keterbatasan |
| `assessment_summary` | `verified_points` (hanya temuan terkonfirmasi), `hypothesis_points`, `recommended_next_steps`, `missing_information`, `limitations` |

Hipotesis bernilai `likely_true_positive`, `likely_false_positive`, atau `insufficient_evidence`. Usulan CWE adalah bantuan pemetaan, bukan klasifikasi.

### 4.3 Grounding (pemeriksaan pasca-model)
`Grounder` (`app/ai/grounding.py`) tidak mempercayai keluaran model:
- id bukti/rujukan/temuan yang tidak pernah diberikan → butir ditolak dan ditandai;
- `support_ratio`: proporsi token pernyataan bukti teramati yang ada di teks bukti yang dikutip;
- inferensi dan hipotesis disebut `grounded` hanya bila mengutip bukti valid;
- remediasi disebut `referenced` hanya bila mengutip rujukan valid;
- CWE yang tidak ada di katalog CWE yang dimuat diberi tanda `cwe_not_in_catalog`;
- pada ringkasan asesmen, poin "terverifikasi" yang mengutip temuan belum terkonfirmasi dipindah ke hipotesis.

Hasil grounding (validitas kutipan, tanda, butir ditolak) disimpan bersama analisis dan ditampilkan di UI.

### 4.4 Privasi
`privacy.redact` selalu menghapus kunci PEM, penugasan rahasia, dan token mirip kunci, juga untuk model lokal. Profil `standard` (jarak jauh) menambah email, path absolut, dan host internal; `strict` juga membuang potongan kode. Jumlah redaksi dicatat pada analisis. Persetujuan jarak jauh per proyek, 1–90 hari, dapat dicabut, dan dicatat di jejak audit.

### 4.5 Penyimpanan dan riwayat versi
Migrasi `0003_ai_intelligence.sql`: `ai_analyses` (append-only, `version_no`, `supersedes_id`, prompt versi dan SHA-256, `kb_snapshot_id`, `input_fingerprint`, seed, penggunaan token/latensi, apakah data meninggalkan perangkat, id persetujuan), `ai_analysis_references` (sumber@versi, lisensi, URI, skor, dikutip atau tidak), `ai_analysis_reviews` + `ai_review_items` (tinjauan analis), `priority_rankings` + `priority_ranking_items`, kolom `assets.criticality` (1–5). Semua tabel baru append-only; tindakan diaudit (`ai.analysis.created`, `ai.analysis.reviewed`, `ai.consent.granted/revoked`, `priority.ranked`, `kb.source.imported/updated`).

## 5. Basis pengetahuan (RAG)

| Sumber | Lisensi | Cara masuk |
|---|---|---|
| MITRE CWE (XML) | CWE Terms of Use | unduh resmi atau berkas lokal; parser `defusedxml` |
| OWASP Cheat Sheet Series | CC BY-SA 4.0 | arsip repositori (commit tercatat) |
| OWASP Top 10:2025 | CC BY-SA 4.0 | arsip repositori (commit tercatat) |
| NIST SP 800-218 (SSDF 1.1) | karya pemerintah AS, tidak dilindungi hak cipta di AS | PDF resmi |
| CVE Records (CVE JSON 5) | CVE Terms of Use | per-ID dari `cvelistV5` atau berkas |
| GitHub Advisory Database (OSV) | CC BY 4.0 | per-ID via OSV atau berkas |
| Dokumen pengguna | wajib diisi pengguna (judul + lisensi) | Markdown, teks, PDF (jenis dikenali dari isi) |

Alur: ingest → ekstraksi metadata (judul, bagian, CWE terkait, URI) → chunking sadar-judul (maks. 1.600 karakter) → snapshot berversi (`active`/`superseded`, diff ditambah/dihapus/berubah, hash konten tanpa label versi) → indeks turunan: BM25 (k1 1,2; b 0,75) + indeks dense cosine eksak (numpy) dengan `nomic-embed-text` (prefiks `search_query:`/`search_document:`) → penggabungan Reciprocal Rank Fusion (k = 60). Bila model embedding tidak ada, pencarian memakai BM25 saja dan hal itu tercatat pada setiap analisis. Setiap rujukan di analisis membawa `source_id@version`, lisensi, dan URI. Evaluasi retrieval (hit@k, MRR@10) ada di kerangka eksperimen.

Belum: snapshot CISA KEV dan FIRST EPSS (kriteria prioritas terkait kosong dan dihitung sebagai data hilang), pembaruan terjadwal, dan pencarian per-CVE otomatis dari temuan.

## 6. Prioritas risiko

Lihat [06 — Prioritisasi](06-prioritisasi.md) untuk definisi kriteria, normalisasi, bobot, data hilang, sensitivitas, dan baseline. Ringkasnya: empat kriteria tak tumpang-tindih (severity teknis, bukti eksploitasi, kekritisan aset, keyakinan bukti), TOPSIS sebagai kandidat, `prio-v1` dan severity saja sebagai baseline; severity teknis selalu ditampilkan terpisah dari peringkat. Implementasi TOPSIS dicek identik dengan `pymcdm` 1.4.1 di tes.

## 7. Human-in-the-loop di aplikasi

| Layar | Fungsi |
|---|---|
| 15 · Analis AI | antrean (urut peringkat prioritas terbaru, lalu severity), analisis ulang (versi baru), pemilih versi, lima bagian terpisah + remediasi + usulan CWE, narasi "bukan bukti", tinjauan analis per analisis dan per butir, peringkat prioritas dengan alasan per temuan |
| 16 · Tinjauan validasi | keputusan status oleh analis dengan alasan wajib dan bukti (untuk terkonfirmasi/perbaikan terverifikasi); id analisis AI yang tampil dicatat pada keputusan |
| 17 · Basis Pengetahuan | sumber, versi, lisensi, umur, pembaruan resmi (diblok saat luring), impor berkas, dokumen pengguna, pencarian dengan sumber@versi |
| 22 · Model AI | mode luring, penyedia, uji koneksi, model terdaftar, persetujuan cloud |
| 13 · Detail temuan | tab "Penjelasan AI" menampilkan analisis terakhir; keputusan validasi mencatat analisis yang terlihat |

Penyesuaian terhadap Figma yang disetujui: blok "Keyakinan model" dan "Faktor penjelas (SHAP)" pada layar 15 diganti bagian berbasis bukti karena belum ada klasifikator XAI-VD yang menghasilkan skor terkalibrasi; urutan layar 16 memakai peringkat prioritas, bukan skor hipotesis; kartu KEV/EPSS di layar 17 belum ada datanya; kartu "Penyedia aktif" ditambahkan pada layar 22. Ringkasan asesmen dan tinjauan korelasi tersedia di engine dan layanan .NET, tetapi belum memiliki tombol di UI.

## 8. Konsumsi sumber daya

Pengukuran dilakukan oleh `python -m lab.run resources` (latensi per analisis, token keluaran per detik, RSS puncak proses Ollama, ukuran model termuat dari `/api/ps`). Angka hanya dilaporkan dari eksekusi tercatat:

- **Runner CI GitHub (CPU, tanpa GPU):** dihasilkan otomatis oleh workflow `ai-experiment` ke `research/results/<id>/resources-*.json`. Lihat [16](16-kerangka-eksperimen.md) untuk angka yang sudah ada.
- **Laptop Anda (mis. 32 GB RAM, VRAM terbatas):** belum diukur. Jalankan di laptop:
  ```bash
  cd engines/security
  uv run python -m lab.run resources --run ../../research/run --models qwen3:4b,qwen2.5:7b --n 5 --host-label "laptop-32gb"
  ```
  Ollama memindahkan sebagian lapisan ke CPU bila VRAM tidak cukup; ini terlihat sebagai `size_vram` < `size` pada `/api/ps` dan dicatat di hasil.

## 9. Batasan yang diketahui

- Kredensial penyedia jarak jauh hanya bertahan selama aplikasi terbuka; penyimpan rahasia OS (ADR-0015) belum dibangun.
- Klasifikator XAI-VD (SHAP/LIME) belum terpasang; analisis LLM adalah komponen terpisah dan tidak menggantikannya.
- KEV/EPSS belum dimuat dan CVSS belum disimpan di SQLite, sehingga kriteria bukti eksploitasi biasanya kosong.
- Bobot AHP dan kustom ada di engine tetapi belum dapat diisi dari aplikasi.
- Kompatibilitas Windows dan macOS hanya diuji di CI (build, tes headless, screenshot), belum dicoba manual.
- Keluaran LLM dapat salah walau lolos grounding: grounding memeriksa kutipan dan kecocokan teks, bukan kebenaran penalaran.
