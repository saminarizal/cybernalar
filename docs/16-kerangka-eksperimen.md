# 16 — Kerangka Eksperimen A–D

> Status: Kerangka diimplementasikan (`engines/security/lab`, workflow `ai-experiment`). Bagian §7 hanya memuat angka yang dihasilkan eksekusi tercatat; tidak ada angka yang ditulis tangan. Tidak ada klaim bahwa model yang diusulkan lebih baik kecuali didukung hasil di §7, dan hasil satu benchmark sintetis tidak boleh digeneralisasi.

## 1. Pertanyaan dan kondisi

| Kondisi | Isi | Pertanyaan |
|---|---|---|
| A | Temuan alat apa adanya (semua dipertahankan; urutan = severity alat) | baseline |
| B | A + analisis LLM tanpa rujukan basis pengetahuan | apa kontribusi LLM saja? |
| C | A + analisis LLM berbasis bukti dengan RAG | apa tambahan rujukan, di atas B? |
| D | C + prioritas kontekstual TOPSIS | apa tambahan prioritas, di atas urutan C? |

Kontribusi tiap komponen dibaca dari selisih berpasangan: B−A (LLM), C−B (RAG), D−C (prioritas). Model, prompt, seed, temperatur, dan himpunan temuan sama antara B dan C; hanya rujukan yang berbeda. Pada sisi prioritas dievaluasi juga varian yang memisahkan pengaruh metode dari pengaruh AI (TOPSIS tanpa AI, TOPSIS dengan hipotesis B, `prio-v1`, severity saja).

## 2. Dataset

| Item | Nilai |
|---|---|
| Benchmark | OWASP Benchmark Python v0.1, commit `f1291485808b66e20ddb6b01b10dc71b3df8c8ba` (GPL-3.0; diunduh saat eksekusi, tidak di-commit) |
| Kebenaran dasar | `expectedresults-0.1.csv`: 1.230 kasus (467 rentan, 763 aman), 14 CWE |
| Pemindai | Bandit 1.9.4; Semgrep 1.190.0 dengan aturan `semgrep-rules` commit `bcee624f7732fd29d7fea9a3256a4aa9d3a9bbe3` (`python/`) |
| Unit evaluasi | temuan setelah impor dan korelasi CyberNalar (importer produk, bukan skrip terpisah) |
| Pelabelan primer | aturan BenchmarkUtils: temuan cocok dengan kasus bila berkas sama dan CWE sama persis; TP bila kasus rentan, FP bila kasus aman; selain itu tidak dinilai |
| Pelabelan sekunder (analisis sensitivitas) | peta kesetaraan aturan/CWE yang ditulis penulis (mis. CWE-95→94, 327→328); dilaporkan terpisah |

Hasil persiapan yang direproduksi lokal dan di CI: 3.890 unit, label primer TP 191 / FP 118 / tidak dinilai 3.581 (sekunder TP 339 / FP 269). Hasil mentah: Bandit 533 (173 dapat dilabeli: 134 TP, 39 FP), Semgrep 3.526 (235 dapat dilabeli: 121 TP, 114 FP). Header lisensi GPL di setiap berkas benchmark dihapus dari potongan kode yang dikirim ke model agar tidak menjadi petunjuk.

Basis pengetahuan untuk C: MITRE CWE (zip resmi, checksum dicatat), OWASP Cheat Sheet Series (commit `b719b7ef2f74624981d6d9108683b4c810a70217`), OWASP Top 10:2025 (commit `3a31f35346c3f4e90f350395124382fa53af2afe`), NIST SP 800-218 (PDF, checksum dicatat).

## 3. Model dan lingkungan
- Ollama v0.40.25 di runner GitHub `ubuntu-latest` (CPU, tanpa GPU), model `qwen3:4b` (`think=false`, `num_ctx` 8192, temperatur 0, seed 61220), embedding `nomic-embed-text`. Konfigurasi eksekusi ada di `research/experiments/request.json`.
- Opsional: penyedia `9router` dengan rahasia repositori `NINEROUTER_API_KEY` dan `NINEROUTER_BASE_URL` (belum dijalankan; data yang dikirim hanya benchmark publik).
- Unit diproses dalam 8 shard paralel; eksekusi yang terputus melanjutkan otomatis (unit yang sudah ada di berkas shard dilewati).

## 4. Prosedur
```bash
scripts/research/prepare.sh research/run         # benchmark, pemindai, dataset, KB (versi dipin)
cd engines/security
uv run python -m lab.run analyze --run ../../research/run --condition B --shard 0/8
uv run python -m lab.run analyze --run ../../research/run --condition C --shard 0/8
uv run python -m lab.run evaluate --run ../../research/run
uv run python -m lab.run resources --run ../../research/run --models qwen3:4b,qwen2.5:7b --host-label "<nama mesin>"
```
Di CI, mengubah `research/experiments/request.json` pada branch `feat/**` menjalankan seluruh alur dan meng-commit hasil ke `research/results/<id>/` (hasil JSON, manifes dataset, checksum unduhan KB, katalog KB, analisis terkompresi, versi Ollama, provenance).

## 5. Metrik
| Aspek | Metrik |
|---|---|
| Triase (A, B, C) | kelas positif = kerentanan nyata; "saring" hanya bila hipotesis `likely_false_positive`; bukti tidak cukup dan analisis gagal = pertahankan (konservatif). Precision temuan yang dipertahankan, retensi TP, tingkat FP tersaring, F1, MCC, akurasi; CI bootstrap 95% (2.000 sampel) |
| Keputusan tegas saja | cakupan dan metrik pada unit yang diberi hipotesis TP/FP |
| Perbandingan berpasangan | uji McNemar eksak A vs B, A vs C, B vs C |
| Grounding penjelasan | proporsi analisis valid, validitas kutipan, butir ditolak, inferensi berdasar bukti, remediasi berujukan |
| Rujukan | relevansi rujukan terhadap CWE kasus |
| Peringkat (D) | AP, nDCG, precision@k terhadap label; bootstrap berpasangan untuk selisih AP antar varian (300 sampel) |
| Retrieval | hit@k dan MRR@10 untuk BM25, dense, dan hibrida, dengan CWE kasus sebagai relevansi |
| Sumber daya | latensi per analisis, token/detik, RSS puncak Ollama, ukuran model termuat dan porsi di VRAM |

## 6. Ancaman validitas
- Benchmark sintetis dan kecil; tidak mewakili kode nyata (lihat RealVuln di [09](09-rencana-riset.md)).
- LLM mungkin pernah melihat OWASP Benchmark saat pelatihan (kontaminasi).
- Pelabelan per berkas+CWE dapat salah melabeli temuan alat yang menunjuk baris lain di berkas yang sama.
- Satu model kecil di CPU; hasil tidak berlaku untuk model lain tanpa eksekusi ulang.
- Kekritisan aset konstan di benchmark, sehingga manfaat C3 tidak dapat diuji di sini; dibutuhkan proyek nyata dengan peringkat ahli (dua anotator, kesepakatan dilaporkan).
- Penilaian manusia (pakar) belum dilakukan; kerangka menyediakan tempat untuk label tambahan di `units.jsonl`.

## 7. Hasil — eksekusi 2026-12-20-qwen3-4b
Sumber: `research/results/2026-12-20-qwen3-4b/` (workflow 50628690331, commit `17349d12`, Ollama 0.40.25, `qwen3:4b`, engine 0.3.0, prompt `cn-ai-2026.12.1`). 309 unit berlabel primer (191 TP, 118 FP), semuanya dianalisis pada B dan C; tidak ada analisis gagal dan tidak ada perbaikan JSON yang diperlukan. Angka di bawah disalin dari `results-qwen3_4b.json`; CI 95% bootstrap.

### 7.1 Triase
| Kondisi | TP dipertahankan | FP disaring | Precision dipertahankan [CI] | Retensi TP [CI] | FP tersaring [CI] | MCC [CI] |
|---|---|---|---|---|---|---|
| A alat apa adanya | 191/191 | 0/118 | 0,618 [0,560; 0,673] | 1,000 | 0,000 | 0,000 |
| B LLM | 178/191 | 29/118 | 0,667 [0,607; 0,722] | 0,932 [0,896; 0,964] | 0,246 [0,173; 0,324] | 0,252 [0,147; 0,356] |
| C LLM + RAG | 189/191 | 7/118 | 0,630 [0,573; 0,685] | 0,990 [0,973; 1,000] | 0,059 [0,019; 0,104] | 0,141 [0,027; 0,236] |

McNemar eksak: A vs B p = 0,0195 (B benar sendiri 29, A benar sendiri 13); A vs C p = 0,180; B vs C p = 0,126. Cakupan keputusan tegas: B 98,1% (6 `insufficient_evidence`), C 100%. Hipotesis C: 300 positif benar, 9 positif palsu; B: 261, 42, 6.

Bacaan: pada benchmark ini, LLM tanpa rujukan (B) menyaring seperempat FP dengan kehilangan 13 TP, dan selisihnya terhadap A signifikan pada α = 0,05. Menambah RAG (C) membuat model jauh lebih jarang menyatakan positif palsu; selisih C terhadap A dan terhadap B tidak signifikan. Data ini **tidak mendukung** klaim bahwa RAG memperbaiki triase.

### 7.2 Grounding dan rujukan
| | B | C |
|---|---|---|
| Validitas kutipan rata-rata | 0,829 | 0,976 |
| Dukungan teks bukti teramati rata-rata | 0,726 | 0,738 |
| Inferensi berdasar bukti | 1,000 | 1,000 |
| Remediasi berujukan | 0,000 (tanpa rujukan) | 0,972 |
| Analisis yang mengutip rujukan | 0 | 305 dari 309 (1.110 kutipan) |
| Rujukan dikutip yang memetakan CWE kasus | — | 0,618 |

RAG menaikkan validitas kutipan dan membuat remediasi dapat ditelusuri ke sumber, tetapi 38% rujukan yang dikutip tidak memetakan CWE kasus (ukuran proksi, bukan penilaian manusia).

### 7.3 Peringkat (D)
| Varian | AP | nDCG@10 | P@10 | P@50 |
|---|---|---|---|---|
| A severity saja | 0,501 | 0,249 | 0,20 | 0,38 |
| `prio-v1` tanpa AI | 0,541 | 0,497 | 0,60 | 0,62 |
| TOPSIS tanpa AI (bobot sama / entropi) | 0,541 | 0,497 | 0,60 | 0,62 |
| TOPSIS + hipotesis B | 0,549 | 0,497 | 0,60 | 0,62 |
| D: TOPSIS + hipotesis C (bobot sama / entropi) | 0,542 | 0,497 | 0,60 | 0,62 |

Selisih AP berpasangan (300 sampel): D − A = +0,040 [0,011; 0,077]; TOPSIS tanpa AI − A = +0,040 [0,010; 0,076]; `prio-v1` − A sama; D − TOPSIS tanpa AI = +0,001 [−0,000; 0,002]; D − TOPSIS+B = −0,010 [−0,032; −0,003].

Bacaan: keuntungan atas severity saja berasal dari kriteria keyakinan bukti (korelasi lintas alat dan keyakinan alat), bukan dari AI, dan TOPSIS tidak berbeda dari `prio-v1` pada data ini (kekritisan aset konstan, bukti eksploitasi kosong). Hipotesis C tidak menambah AP; hipotesis B sedikit lebih baik daripada C.

Evaluasi lanjutan (2026-12-23, [QA §6](qa/experimental-evaluation-report.md#6-peringkat-d)): urutan acak memberi AP rata-rata 0,625 [0,574; 0,679] (prevalensi TP 0,618), sehingga **semua varian di atas berada di bawah urutan acak** terhadap label kerentanan nyata; severity alat berkorelasi terbalik dengan label pada dataset ini (*high* 53 TP/60 FP, *low* 103 TP/14 FP). Keuntungan atas severity saja tetap ada, tetapi tidak menunjukkan bahwa peringkat menempatkan kerentanan nyata lebih dulu.

### 7.4 Retrieval
Relevansi proksi: potongan memetakan CWE kategori kasus. 309 kueri, snapshot `701dee2c04762151`.
| Mode | hit@1 | hit@3 | hit@5 | hit@10 | MRR@10 |
|---|---|---|---|---|---|
| BM25 | 0,495 | 0,722 | 0,832 | 1,000 | 0,645 |
| Dense | 0,718 | 0,922 | 0,922 | 0,935 | 0,822 |
| Hibrida (RRF) | 0,654 | 0,922 | 0,935 | 0,997 | 0,764 |

Pada proksi ini dense lebih baik di peringkat atas, hibrida paling baik pada hit@10; bobot RRF belum disetel.

### 7.5 Sumber daya (runner GitHub `ubuntu-latest`, 4 vCPU, 15,6 GB RAM, tanpa GPU)
| Model | Ukuran termuat | Latensi median B / C | Token prompt median B / C | Prompt token/s | Keluaran token/s |
|---|---|---|---|---|---|
| qwen3:4b | 3,89 GB, 0 di VRAM | 195 s / 287 s | 1.866 / 3.000 | 21,4 | 5,1 |
| qwen2.5:7b | 5,47 GB, 0 di VRAM | 223 s / 356 s | 1.864 / 3.012 | 14,2 | 3,9 |

Latensi median eksperimen penuh (309 unit): B 152 s, C 227 s. Nilai `ollama_peak_rss_gb` (0,05) di berkas sumber daya **tidak valid**: skrip mengukur proses klien, bukan server Ollama; ukuran model termuat dari `/api/ps` dipakai sebagai gantinya. Pengukuran laptop Anda belum dilakukan.

### 7.6 Batas penafsiran
Satu model, satu benchmark sintetis, satu seed, tanpa penilaian pakar. Hasil ini tidak menunjukkan bahwa model yang diusulkan meningkatkan kinerja secara umum.
