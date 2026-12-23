# Laporan Evaluasi Eksperimental A–D

> 2026-12-23 · Data: run `2026-12-20-qwen3-4b` (qwen3:4b lokal lewat Ollama di GitHub Actions, prompt `cn-ai-2026.12.1`, engine 0.3.0) · Evaluasi ulang tanpa memanggil model: `python -m lab.extended` · Hasil mentah: `research/results/2026-12-20-qwen3-4b/extended/` (`extended.json`, `by-category.csv`, `by-tools.csv`, `errors.csv`).

## 1. Reproduksibilitas
Dataset dibangun ulang di lingkungan terpisah dari commit OWASP Benchmark Python `f1291485…`, Bandit 1.9.4, Semgrep 1.190.0 dengan aturan commit `bcee624f…` (`scripts/research/prepare.sh`). Hasil: 3.890 unit, label TP 191 / FP 118 / tanpa label 3.581 — **sama persis** dengan `dataset-manifest.json` run CI. Ke-309 unit berlabel cocok satu per satu dengan ID di rekaman analisis B dan C (309/309). SHA-256 `units.jsonl` hasil bangun ulang: `478825f5…709c`.

## 2. Desain
- Unit: 309 temuan berlabel (aturan label: CWE hasil alat = CWE kategori uji, `BenchmarkUtils`), dianalisis di kondisi B dan C.
- A = hasil alat apa adanya (semua dipertahankan). B = LLM tanpa rujukan. C = LLM + RAG (hybrid BM25 + dense, top-4). D = C + prioritas TOPSIS.
- Kelas positif = kerentanan nyata. Prediksi "pertahankan" = positif; `likely_false_positive` = saring. Aturan utama: `insufficient_evidence` dipertahankan (sensitivitas: disaring).
- Uji: McNemar eksak berpasangan; CI 95% bootstrap (2.000 sampel, seed 20261220).

## 3. Klasifikasi (triase)
| Kondisi | TP | FP | FN | TN | Accuracy | Precision | Recall | F1 | FPR | FNR | MCC |
|---|---|---|---|---|---|---|---|---|---|---|---|
| A pemindai | 191 | 118 | 0 | 0 | 0,618 | 0,618 | 1,000 | 0,764 | 1,000 | 0,000 | 0,000 |
| B LLM | 178 | 89 | 13 | 29 | 0,670 | 0,667 | 0,932 | 0,777 | 0,754 | 0,068 | 0,252 |
| C LLM + RAG | 189 | 111 | 2 | 7 | 0,634 | 0,630 | 0,990 | 0,770 | 0,941 | 0,010 | 0,141 |

CI 95%: B accuracy [0,618; 0,718], precision [0,607; 0,722], recall [0,896; 0,964], FPR [0,676; 0,827]; C accuracy [0,579; 0,686], precision [0,573; 0,685], recall [0,973; 1,000], FPR [0,896; 0,981].

McNemar terhadap A: B — A benar saja 13, B benar saja 29, p = 0,0195; C — 2 vs 7, p = 0,180; B vs C (dari run CI) p = 0,126.

**Interpretasi.** B mengurangi FPR dari 1,00 ke 0,75 dengan biaya kehilangan 13 dari 191 kerentanan nyata (FNR 6,8%); perbedaannya dari A signifikan pada α = 0,05. C hampir tidak menyaring (9 dari 309 dihipotesiskan positif palsu, 7 di antaranya benar), sehingga perbedaannya dari A tidak signifikan. Hipotesis yang ditawarkan: rujukan RAG berisi definisi CWE yang cocok dengan pola kode, sehingga model condong menegaskan laporan alat. Hipotesis ini belum diuji.

## 4. Ablasi dan sensitivitas
| Variasi | Hasil |
|---|---|
| RAG dihapus (C → B) | FPR 0,941 → 0,754, FNR 0,010 → 0,068 |
| `insufficient_evidence` ikut disaring | B: TN 29 → 32, FN 13 → 16, accuracy tetap 0,670, McNemar vs A p = 0,0293. C tidak berubah (C tidak pernah abstain) |
| Hanya keputusan tegas | B cakupan 98,1% (303 unit), precision 0,671, recall 0,931; C cakupan 100% |
| Label sekunder (peta ekuivalensi CWE penulis) | Tidak dapat dinilai: rekaman hanya ada untuk 309 unit label utama, dan label sekundernya identik untuk unit itu |
| Per alat | Bandit (133 unit): B menyaring 11 FP dan 11 TP; C 3 FP, 0 TP. Semgrep (136): B 18 FP, 2 TP; C 4 FP, 2 TP. Bandit+Semgrep (40): tidak ada yang disaring |
| Per kategori | Semua 16 unit `xss` berlabel FP; B menyaring 1, C 0. `weakrand` 77 TP: B membuang 3 |

## 5. Retrieval (kondisi C)
Relevansi = chunk memetakan CWE kategori uji (proksi, bukan penilaian manusia).

Evaluasi penuh basis pengetahuan (run CI, snapshot `701dee2c04762151`, 309 kueri):

| Mode | Hit@1 | Hit@3 | Hit@5 | Hit@10 | MRR@10 |
|---|---|---|---|---|---|
| BM25 | 0,495 | 0,722 | 0,832 | 1,000 | 0,645 |
| Dense | 0,718 | 0,922 | 0,922 | 0,935 | 0,822 |
| Hybrid (dipakai C) | 0,654 | 0,922 | 0,935 | 0,997 | 0,764 |

Rujukan yang benar-benar diberikan ke model di C (top-4, dari rekaman): Precision@1 0,654, @2 0,657, @3 0,617, @4 0,589; Hit@4 (akurasi pengambilan bukti) 0,922 — 24 dari 309 kueri tanpa rujukan relevan di top-4; MRR@4 0,754. Rujukan yang dikutip model relevan 61,8%; yang tidak dikutip 33,3%. **Recall@K tidak dihitung**: jumlah chunk relevan per kueri di seluruh basis pengetahuan tidak tercatat dalam rekaman. Pada data ini, hybrid di bawah dense pada Hit@1 dan MRR.

## 6. Peringkat (D)
| Varian | AP | NDCG@10 | NDCG@50 | NDCG penuh | Spearman (posisi vs label) |
|---|---|---|---|---|---|
| Urutan acak (2.000 permutasi) | 0,625 [0,574; 0,679] | 0,615 [0,261; 0,927] | 0,618 [0,473; 0,758] | — | — |
| A severity saja | 0,501 | 0,249 | 0,364 | 0,828 | +0,353 |
| prio-v1 / TOPSIS tanpa AI (bobot sama atau entropi) | 0,541 | 0,497 | 0,577 | 0,854 | +0,303 |
| TOPSIS + hipotesis B | 0,549 | 0,497 | 0,577 | 0,856 | +0,262 |
| **D** TOPSIS + hipotesis C | 0,542 | 0,497 | 0,577 | 0,854 | +0,300 |

Bootstrap berpasangan AP (run CI, 300 sampel): D − A +0,040 [0,011; 0,077]; D − TOPSIS tanpa AI +0,001 [−0,000; 0,002]; D − TOPSIS+B −0,010 [−0,032; −0,003].

Kesepakatan peringkat: Spearman prio-v1 ~ TOPSIS tanpa AI = 1,000; TOPSIS tanpa AI ~ D = 0,998; severity ~ D = 0,965.

**Hasil negatif utama.** Semua varian peringkat berada **di bawah urutan acak** dalam AP (0,50–0,55 vs 0,625) dan Spearman positif (kerentanan nyata cenderung di bawah). Penyebab yang terlihat di data: severity alat berkorelasi terbalik dengan label — *high* 53 TP / 60 FP, *low* 103 TP / 14 FP. Pada OWASP Benchmark tidak ada KEV, EPSS, atau kekritisan aset, sehingga TOPSIS hampir sama dengan prio-v1 (Spearman 1,000) dan bobot entropi tidak mengubah urutan. Ini berarti eksperimen D pada dataset ini **tidak menguji** kontribusi kriteria kontekstual, dan label "kerentanan nyata" bukan ukuran risiko (kerentanan nyata berseverity rendah memang wajar berperingkat rendah). D tidak lebih baik dari TOPSIS tanpa AI, dan sedikit di bawah TOPSIS dengan hipotesis B.

## 7. Efisiensi
| | B | C |
|---|---|---|
| Rekaman / gagal / percobaan ulang | 309 / 0 / 0 | 309 / 0 / 0 |
| Waktu dinding per temuan, median / p90 / maks (s) | 151,8 / 207,5 / 391,7 | 226,8 / 320,8 / 448,0 |
| Total waktu analisis (jam) | 13,12 | 20,09 |
| Token prompt median / total | 1.764 / 546.009 | 3.013 / 930.175 |
| Token keluaran median / total | 650 / 211.084 | 707 / 226.520 |
| Data keluar perangkat | 0 | 0 |

Lingkungan: runner GitHub ubuntu-latest, 4 vCPU, 15,61 GB RAM, tanpa GPU. Uji sumber daya (10 panggilan per model): qwen3:4b muat pertama 3,6 s, laju keluaran median 5,13 token/s, ukuran model termuat menurut `ollama ps` 3,89 GB; qwen2.5:7b 6,6 s, 3,88 token/s, 5,47 GB. Konsumsi memori proses Ollama **tidak terukur** (nilai 0,05 GB tercatat tidak valid; lihat docs/16 §7).

## 8. Analisis kesalahan
`errors.csv` berisi 212 kesalahan triase dengan rasional model: B 13 TP disaring + 86 FP dipertahankan dengan keyakinan; C 2 TP disaring + 111 FP dipertahankan.
- TP yang dibuang B terpusat di deserialisasi (5 dari 31 TP, aturan Bandit B403 = impor modul `pickle`), command injection (2, B404 impor `subprocess`), weakrand (3, B311). Pola: aturan berbasis impor modul yang menurut model "tidak membuktikan" penggunaan berbahaya.
- Dua TP yang dibuang C: `securecookie` dari aturan Semgrep `secure-set-cookie` (BenchmarkTest00065, 00066).
- FP yang dipertahankan: C mempertahankan seluruh 16 FP `xss` dan 40 FP `xxe`. Dugaan (belum diverifikasi): model menilai pola kode berbahaya, sedangkan label benchmark juga bergantung pada kecocokan CWE dan apakah berkas uji memang rentan.
Analisis kualitatif lebih jauh (mengapa rasional salah) memerlukan pembaca manusia.

## 9. Review pakar
**Belum dilakukan.** Tidak ada pakar yang menilai rasional atau label. Protokol yang disarankan: dua penilai keamanan independen menilai sampel berstrata (mis. 60 unit: per kondisi × benar/salah) pada kebenaran hipotesis, kesesuaian bukti yang dikutip, dan kegunaan remediasi (skala 1–5), lalu kesepakatan antar-penilai dengan kappa Cohen. Hasil belum ada.

## 10. Ancaman validitas
- **Konstruk.** Label OWASP Benchmark menilai kecocokan CWE per berkas uji, bukan eksploitabilitas; "FP" termasuk laporan alat dengan CWE berbeda pada kode yang memang rentan. Relevansi retrieval memakai proksi CWE. Ranking dinilai terhadap label kerentanan nyata, bukan risiko.
- **Internal.** Satu model (qwen3:4b), satu prompt, satu seed, `think=false`; tanpa pengulangan untuk variasi stokastik. Unit tidak independen penuh (beberapa unit per berkas uji).
- **Eksternal.** Satu bahasa (Python), kode sintetis benchmark, dua pemindai SAST; tidak ada DAST/SCA. Hasil tidak dapat digeneralisasi ke kode produksi.
- **Kesimpulan statistik.** n = 309; C hanya 9 keputusan saring, sehingga daya uji untuk C rendah. Banyak perbandingan tanpa koreksi kelipatan.
- **Kriteria kontekstual** (KEV, EPSS, kekritisan aset) tidak ada di dataset, sehingga kontribusi D tidak teruji.
