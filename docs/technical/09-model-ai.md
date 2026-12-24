# 09 — AI Model Documentation

> Bentuk: kartu model untuk komponen AI CyberNalar 0.2.0 · Desain rinci: [docs/15](../15-ai-intelligence-engine.md) · Keputusan: ADR-0013, ADR-0020, ADR-0021, ADR-0022

## 1. Ringkasan
CyberNalar **tidak melatih model sendiri**. Analisis AI memanggil model bahasa besar pihak ketiga yang dijalankan pengguna, secara bawaan Ollama lokal, dengan prompt dan skema keluaran milik CyberNalar. Hasil model diperiksa ulang oleh engine sebelum ditampilkan sebagai **hipotesis**, dan hipotesis tidak pernah menjadi keputusan validasi.

| Butir | Nilai 0.2.0 |
|---|---|
| Model analisis bawaan | `qwen3:4b` via Ollama (Apache-2.0), `think=false`, `num_ctx` 8192, batas waktu 300 s |
| Model embedding bawaan | `nomic-embed-text` via Ollama (Apache-2.0) |
| Penyedia lain | OpenAI-compatible dan 9Router (milik pengguna); selalu dihitung jarak jauh |
| Versi prompt | `cn-ai-2026.12.1` (SHA-256 templat dicatat di setiap analisis) |
| Tugas | `finding_analysis`, `correlation_review`, `assessment_summary` (dua terakhir belum punya tombol di UI) |
| Keluaran | JSON dengan skema Pydantic `FindingAnalysis`, divalidasi; satu kali perbaikan |
| Model klasifikasi lokal dan SHAP/LIME | **Belum tersedia** (job `ai.analyze` dicadangkan untuk XAI-VD) |

Model pihak ketiga tidak dibundel dan bukan bagian dari ciptaan CyberNalar. Lisensinya mengikuti penerbit model.

## 2. Penggunaan yang dimaksud
- Membantu analis membaca temuan pemindai: merangkum bukti, mengusulkan hipotesis (`likely_true_positive`, `likely_false_positive`, `insufficient_evidence`), mengusulkan CWE sebagai bantuan pemetaan, dan menyarankan remediasi dengan rujukan.
- Membantu urutan peninjauan dan memberi masukan opsional untuk prioritas.

Bukan penggunaan yang dimaksud:

- Mengonfirmasi atau menolak kerentanan tanpa keputusan manusia.
- Menggantikan pengujian keamanan.
- Menilai sistem yang tidak diotorisasi.

## 3. Masukan
`FindingInput` berisi metadata temuan dan hingga 20 item bukti (E1…En) berjenis `scanner_result`, `code_snippet`, `http_exchange`, `analyst_note`, `related_result`, atau `dependency`, ditambah rujukan basis pengetahuan R1…Rk (bawaan k = 4) bila RAG dipakai.

Semua masukan dianggap tidak tepercaya. Masukan dibungkus pagar `<<<UNTRUSTED-{nonce} …>>>` dengan nonce per permintaan, string pagar dihapus dari data, dan instruksi sistem melarang model mengikuti perintah di dalam data.

## 4. Keluaran dan grounding
Bagian keluaran: ringkasan, bukti teramati (mengutip E-n), inferensi dengan keyakinan dan dasar, hipotesis dengan rasional, usulan CWE, langkah remediasi (mengutip R-n), rujukan yang dipakai, informasi yang hilang, dan keterbatasan model.

`Grounder` memeriksa keluaran:

- butir yang mengutip id tidak dikenal ditolak;
- `support_ratio` dihitung dari token pernyataan yang ada di bukti yang dikutip;
- inferensi dan hipotesis disebut grounded hanya bila mengutip bukti valid;
- remediasi disebut referenced hanya bila mengutip rujukan valid;
- CWE di luar katalog diberi tanda;
- poin "terverifikasi" pada ringkasan asesmen yang mengutip temuan belum terkonfirmasi dipindah ke hipotesis.

.NET menyimpan label hipotesis hanya bila grounding menyatakannya didukung bukti valid. Bila tidak, label kosong.

## 5. Privasi dan lokalitas
- Model dihitung lokal hanya bila host-nya loopback dan namanya bukan `*-cloud` atau `:cloud`. Penyedia lain dihitung jarak jauh.
- Model jarak jauh memerlukan persetujuan per proyek (1–90 hari, dapat dicabut, diaudit). Mode offline memblokirnya sepenuhnya.
- Redaksi `local` selalu menghapus kunci PEM, penugasan rahasia, dan token mirip kunci. Profil `standard` (jarak jauh) juga menghapus email, path absolut, dan host internal. Profil `strict` juga membuang potongan kode.
- Kunci API penyedia hanya disimpan di memori proses selama aplikasi terbuka dan dikirim lewat header yang tidak dicatat.

## 6. Retrieval-Augmented Generation
Ingest sumber berlisensi, lalu chunking sadar-judul (maksimal 1.600 karakter), snapshot berversi, dan indeks BM25 (k1 1,2; b 0,75) ditambah indeks dense cosine eksak (NumPy) dengan `nomic-embed-text`. Keduanya digabung dengan Reciprocal Rank Fusion (k = 60). Tanpa model embedding, pencarian memakai BM25 saja dan hal itu tercatat. Setiap rujukan membawa `source_id@version`, lisensi, dan URI. Sumber: CWE, OWASP Cheat Sheet Series, OWASP Top 10:2025, NIST SP 800-218, CVE JSON 5, GitHub Advisory Database (OSV), dan dokumen pengguna.

## 7. Kinerja terukur
Satu eksekusi, `2026-12-20-qwen3-4b`, 309 temuan berlabel dari OWASP Benchmark Python, runner CPU 4 vCPU. Rincian: [10](10-eksperimen-riset.md).

| Ukuran | Tanpa RAG (B) | Dengan RAG (C) |
|---|---|---|
| Accuracy | 0,670 | 0,634 |
| Precision | 0,667 | 0,630 |
| Recall | 0,932 | 0,990 |
| FPR | 0,754 | 0,941 |
| MCC | 0,252 | 0,141 |
| McNemar vs pemindai saja | p = 0,0195 | p = 0,180 |
| Median waktu per temuan | 151,8 s | 226,8 s |
| Data keluar perangkat | 0 | 0 |

Tafsiran: tanpa RAG, model menyaring 29 dari 118 positif palsu dan membuang 13 dari 191 kerentanan nyata. Dengan RAG, model hampir tidak menyaring. Rujukan yang diberikan di C relevan 92,2% pada Hit@4.

## 8. Batasan dan risiko
- Model kecil (4B) di CPU. Hasilnya belum berlaku untuk model atau perangkat keras lain.
- Satu prompt, satu seed, satu run; variasi stokastik belum diukur (AUD-05).
- Benchmark sintetis Python; kemungkinan kontaminasi data latih.
- Belum ada review pakar atas rasional.
- Hipotesis bisa salah dengan keyakinan tinggi, misalnya C mempertahankan seluruh 16 positif palsu `xss`. Karena itu keputusan manusia diwajibkan.
- Analisis lambat di CPU (AUD-12).

## 9. Pemeliharaan model
Mengganti model bawaan atau versi prompt mengubah perilaku. Setiap perubahan harus disertai eksekusi ulang kerangka A–D dan pembaruan dokumen ini (lihat [14](14-pemeliharaan.md) §6).
