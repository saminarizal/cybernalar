# 10 — Research Experiment Documentation

> Kerangka: [docs/16](../16-kerangka-eksperimen.md) · Laporan evaluasi: [docs/qa/experimental-evaluation-report.md](../qa/experimental-evaluation-report.md) · Hasil mentah: `research/results/2026-12-20-qwen3-4b/` · Kode: `engines/security/lab/`, `scripts/research/`

## 1. Pertanyaan riset yang didukung kerangka
| Kondisi | Isi | Pertanyaan |
|---|---|---|
| A | Hasil alat apa adanya | Baseline |
| B | A + analisis LLM tanpa rujukan | Apa kontribusi LLM? (B − A) |
| C | A + analisis LLM berbasis bukti dengan RAG | Apa tambahan RAG? (C − B) |
| D | C + prioritas kontekstual TOPSIS | Apa tambahan prioritas? (D − C) |

Model, prompt, seed, temperatur, dan himpunan temuan sama antara B dan C. Yang berbeda hanya rujukan. Varian D dipisah untuk memisahkan pengaruh metode dari pengaruh AI: TOPSIS tanpa AI, TOPSIS dengan hipotesis B, prio-v1, dan severity saja.

## 2. Dataset
| Butir | Nilai |
|---|---|
| Benchmark | OWASP Benchmark Python v0.1, commit `f1291485808b66e20ddb6b01b10dc71b3df8c8ba` (GPL-3.0; diunduh saat eksekusi, tidak di-commit) |
| Kebenaran dasar | `expectedresults-0.1.csv`: 1.230 kasus (467 rentan, 763 aman), 14 CWE |
| Pemindai | Bandit 1.9.4; Semgrep 1.190.0 dengan aturan commit `bcee624f…` (`python/`) |
| Unit | Temuan setelah impor dan korelasi oleh importer produk: 3.890 unit |
| Label primer | Berkas sama dan CWE sama dengan kasus (aturan BenchmarkUtils): TP 191, FP 118, sisanya tidak dinilai |
| Label sekunder | Peta kesetaraan CWE buatan penulis (TP 339, FP 269); hanya untuk sensitivitas |
| Reproduksi | Dibangun ulang di lingkungan terpisah dengan hasil identik; SHA-256 `units.jsonl` `478825f5…709c`; 309/309 ID berlabel cocok dengan rekaman B dan C |

Header lisensi GPL dihapus dari potongan kode yang dikirim ke model agar tidak menjadi petunjuk.

## 3. Lingkungan dan prosedur
- Ollama v0.40.25 di runner GitHub `ubuntu-latest` (4 vCPU, 15,6 GB RAM, tanpa GPU).
- Model `qwen3:4b`: `think=false`, `num_ctx` 8192, temperatur 0, seed 61220. Embedding `nomic-embed-text`. Prompt `cn-ai-2026.12.1`. Engine 0.3.0.
- Basis pengetahuan C: MITRE CWE, OWASP Cheat Sheet Series dan OWASP Top 10:2025 (commit dicatat), NIST SP 800-218 (checksum dicatat).
- Perintah:
  ```bash
  scripts/research/prepare.sh research/run
  cd engines/security
  uv run python -m lab.run analyze --run ../../research/run --condition B --shard 0/8
  uv run python -m lab.run analyze --run ../../research/run --condition C --shard 0/8
  uv run python -m lab.run evaluate --run ../../research/run
  uv run python -m lab.extended --units <units.jsonl> --results <folder hasil> --out <folder keluaran>   # evaluasi lanjutan tanpa memanggil model
  ```
- Di CI, mengubah `research/experiments/request.json` pada branch `feat/**` menjalankan seluruh alur (workflow `ai-experiment`) dan meng-commit hasil beserta provenance.

## 4. Metrik dan uji statistik
- Triase: TP, FP, FN, TN, accuracy, precision, recall, F1, FPR, FNR, MCC; CI 95% bootstrap (2.000 sampel, seed 20261220); McNemar eksak berpasangan.
- Retrieval: Hit@k dan MRR@10 (BM25, dense, hybrid); Precision@k dan Hit@4 rujukan yang diberikan.
- Peringkat: AP, NDCG@10, NDCG@50, Spearman; bootstrap berpasangan selisih AP (300 sampel).
- Efisiensi: waktu per temuan, token, dan data keluar perangkat.

## 5. Hasil (eksekusi 2026-12-20-qwen3-4b)
| Kondisi | TP | FP | FN | TN | Accuracy | Precision | Recall | FPR | MCC |
|---|---|---|---|---|---|---|---|---|---|
| A | 191 | 118 | 0 | 0 | 0,618 | 0,618 | 1,000 | 1,000 | 0,000 |
| B | 178 | 89 | 13 | 29 | 0,670 | 0,667 | 0,932 | 0,754 | 0,252 |
| C | 189 | 111 | 2 | 7 | 0,634 | 0,630 | 0,990 | 0,941 | 0,141 |

- McNemar: B vs A p = 0,0195; C vs A p = 0,180; B vs C p = 0,126.
- Retrieval (309 kueri): Hit@1 BM25 0,495, dense 0,718, hybrid 0,654; MRR@10 0,645, 0,822, 0,764.
- Peringkat: semua varian di bawah urutan acak dalam AP (0,50–0,55 vs 0,625). TOPSIS tanpa AI identik dengan prio-v1 (Spearman 1,000). Selisih AP D − TOPSIS tanpa AI +0,001 [−0,000; 0,002].
- Efisiensi: median 151,8 s (B) dan 226,8 s (C) per temuan; total 13,1 dan 20,1 jam; 0 byte keluar perangkat.

## 6. Kesimpulan yang dapat dan tidak dapat ditarik
Dapat ditarik, untuk dataset, model, dan konfigurasi ini saja:

- LLM tanpa RAG mengurangi FPR secara signifikan, dengan biaya kehilangan 6,8% kerentanan nyata.
- RAG dengan definisi CWE tidak meningkatkan triase. Model cenderung menegaskan laporan alat. Ini hipotesis yang belum diuji.

Belum dapat ditarik:

- Generalisasi ke model lain, bahasa lain, kode produksi, atau alat DAST dan SCA.
- Manfaat prioritas kontekstual. Kriteria KEV, EPSS, dan kekritisan aset tidak bervariasi di dataset ini, dan snapshot KEV/EPSS belum ada di produk.
- Kualitas rasional menurut pakar.

## 7. Ancaman validitas
- **Konstruk:** label benchmark menilai kecocokan CWE per berkas, bukan eksploitabilitas; relevansi retrieval memakai proksi CWE; peringkat dinilai terhadap label kerentanan, bukan risiko.
- **Internal:** satu model, prompt, seed, dan run; unit tidak sepenuhnya independen.
- **Eksternal:** satu bahasa, kode sintetis, dua pemindai SAST.
- **Kesimpulan statistik:** n = 309; C hanya memberi 9 keputusan saring sehingga daya ujinya rendah; tanpa koreksi uji berganda.
- **Kontaminasi:** model mungkin pernah melihat OWASP Benchmark.

## 8. Pekerjaan riset yang belum dilakukan
1. Pengulangan B dan C dengan beberapa seed dan minimal satu model lain (AUD-05).
2. Review pakar: dua penilai, sampel berstrata sekitar 60 unit, kappa Cohen (AUD-05).
3. Dataset dengan variasi KEV, EPSS, dan kekritisan aset, serta urutan rujukan pakar untuk D (AUD-06).
4. Uji usabilitas dengan peserta (AUD-03).
5. Pengukuran di perangkat sasaran, misalnya T470.
