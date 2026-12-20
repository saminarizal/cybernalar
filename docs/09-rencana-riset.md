# 09 — Rencana Riset (Tesis XAI-VD)

> Status: Draft Phase 0, diperbarui 2026-12-20 · **pertanyaan penelitian tetap menunggu konfirmasi pembimbing (D11)** · tidak ada metrik yang diklaim di dokumen ini. Keputusan pengguna 2026-12-20: kondisi A–D menjadi inti riset, XAI-VD menjadi pelengkap; dataset awal benchmark publik; Ollama lokal di CI ditambah skrip untuk laptop, 9Router opsional; TOPSIS kandidat dengan prio-v1 sebagai baseline.

## 1. Posisi CyberNalar dalam tesis
CyberNalar adalah **artefak aplikasi** tesis XAI-VD: tempat model XAI-VD (SHAP/LIME) dipakai pada temuan nyata dari alat SAST, dievaluasi terhadap baseline, dan diuji kegunaannya bagi analis.

## 2. Lanskap terkait (2024–2026, dicek 2026-12-19)
| Karya | Inti | Relevansi |
|---|---|---|
| ZeroFalse (arXiv 2510.02534) | LLM + konteks CWE untuk mengurangi false positive SAST | Pembanding LLM-judge |
| Sifting the Noise (arXiv 2601.22952, Jan 2026) | Perbandingan agen LLM untuk penyaringan FP pada OWASP Benchmark | Baseline dan protokol |
| LLM untuk penilaian temuan SAST (arXiv 2506.16899) | LLM mengurangi FP sambil menjaga TPR | Metrik "FP tanpa kehilangan TP" |
| SAST-Genius (arXiv 2509.15433) | Semgrep + LLM fine-tuned untuk triase | Pembanding hibrida |
| QASecClaw (arXiv 2605.01885) | Multi-agen LLM, OWASP Benchmark v1.2 | Pembanding terbaru |
| STAF (arXiv 2604.18525, EASE 2026) | Sentence-transformer untuk menyaring peringatan non-actionable | Model kecil lokal, paling dekat dengan arah N1 |
| Survei AWI (arXiv 2312.00324) | ML untuk identifikasi peringatan actionable | Kerangka SLR |
| Tesis MSc TU Delft 2026 (Ning) | ML klasik vs LLM untuk skor actionability (NASCAR) | Perbandingan biaya–kinerja |
| RealVuln (arXiv 2604.13764) | Benchmark pemindai pada kode dunia nyata | Ancaman validitas benchmark sintetis |
| Kalakoti dkk. (arXiv 2506.07882) | Evaluasi SHAP/LIME/IG/DeepLIFT untuk triase alert NIDS | Metode evaluasi XAI |

**Temuan penting:** penyaringan FP SAST berbasis LLM sudah ramai. Kebaruan harus dipersempit; kandidat di §3. SLR (PRISMA) wajib sebelum kerangka dibekukan.

## 3. Kandidat kontribusi (perlu persetujuan pembimbing)
| ID | Kontribusi | Pertanyaan |
|---|---|---|
| N1 | Model kecil lokal yang dapat dijelaskan (XAI-VD) vs LLM-judge untuk triase temuan SAST | Bagaimana trade-off akurasi–biaya–privasi, khususnya FP yang ditolak tanpa kehilangan TP? |
| N2 | Kualitas penjelasan | Seberapa setia (faithfulness) dan stabil atribusi SHAP/LIME pada triase temuan? |
| N3 | Abstain terkalibrasi | Apakah abstain menurunkan kesalahan berisiko (menolak TP) dengan biaya cakupan yang wajar? |
| N4 | Studi pengguna kecil | Apakah penjelasan membantu analis memvalidasi lebih akurat/cepat? (perlu etika & peserta) |

Usulan Phase 0 adalah N1 + N2. Per 2026-12-20 fokus diubah:

| ID | Kontribusi | Pertanyaan | Status |
|---|---|---|---|
| R1 | Analisis LLM lokal berbasis bukti untuk triase temuan SAST (B vs A) | Berapa FP tersaring dan TP yang hilang dibanding temuan alat apa adanya? | Kerangka dan alur CI ada ([16](16-kerangka-eksperimen.md)) |
| R2 | Tambahan RAG dengan rujukan berversi (C vs B) | Apakah rujukan mengubah mutu triase dan grounding penjelasan? | Idem |
| R3 | Prioritas kontekstual TOPSIS (D vs C dan baseline) | Apakah urutan TOPSIS menaikkan temuan nyata lebih awal dibanding severity alat dan prio-v1, dan seberapa stabil? | Idem; kekritisan aset perlu data proyek nyata |
| R4 | XAI-VD (N1/N2) sebagai pelengkap | Bagaimana klasifikator kecil yang dapat dijelaskan dibanding analisis LLM? | Menunggu D3 |

N3 (abstain) diwakili hipotesis `insufficient_evidence` dan metrik cakupan keputusan tegas; N4 (studi pengguna) tetap opsional.

## 4. Dataset kandidat (diverifikasi lebih lanjut di Phase 1)
| Dataset | Ground truth | Catatan |
|---|---|---|
| OWASP Benchmark Java v1.2 | `expectedresults-1.2.csv`, ±2.740 kasus, label benar/palsu per CWE | Sintetis; dipakai luas sehingga perbandingan mudah |
| OWASP Benchmark Python | v0.1, 1.230 kasus (467 rentan, 763 aman), 14 CWE; dipakai di [16](16-kerangka-eksperimen.md) | Dipin ke commit; GPL-3.0, diunduh saat eksekusi |
| NIST Juliet (SARD) | Kasus CWE tunggal C/C++/Java | Sintetis |
| Data tesis XAI-VD | Tergantung D3 | — |
| Proyek nyata + anotasi manual | Dibuat sendiri | Validitas eksternal; butuh 2 anotator |

Alur pembuatan data: jalankan beberapa SAST (di luar CyberNalar, versi di-pin) → SARIF → impor → cocokkan dengan ground truth → label TP/FP per temuan.

## 5. Metrik
Definisi operasional dan uji untuk kondisi A–D ada di [16](16-kerangka-eksperimen.md) §5. Daftar Phase 0:
Precision, recall, F1, MCC, FPR, *FP filtered at 100% TP retained* (bila relevan), AUROC, ECE (kalibrasi), coverage vs risk (abstain), waktu inferensi dan RAM di T470, metrik faithfulness/stabilitas penjelasan. Uji signifikansi berpasangan (McNemar / bootstrap CI).

## 6. Reproduksibilitas
- Lab menyimpan: hash dataset, versi alat SAST, versi model, seed, konfigurasi, lingkungan (lockfile).
- Ekspor paket eksperimen (CSV + JSON + konfigurasi) untuk lampiran tesis.
- Angka di naskah hanya dari eksekusi Lab yang tercatat; tidak ada angka manual.

## 7. Ancaman validitas
Benchmark sintetis tidak mewakili kode nyata; label OWASP Benchmark per kasus, bukan per temuan alat; kebocoran data bila model XAI-VD dilatih pada dataset yang sama; LLM-judge mungkin pernah melihat OWASP Benchmark saat pelatihan.
