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

## 7. Hasil
Belum ada eksekusi lengkap yang tercatat pada saat dokumen ini ditulis. Hasil akan ditambahkan dari `research/results/2026-12-20-qwen3-4b/` setelah workflow selesai.
