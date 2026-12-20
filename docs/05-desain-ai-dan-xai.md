# 05 — Desain AI dan Explainable AI (XAI-VD)

> Status: Draft Phase 0, diperbarui 2026-12-20. Komponen yang sudah dibangun adalah **analisis LLM berbasis bukti, basis pengetahuan RAG, dan prioritas kontekstual** ([15](15-ai-intelligence-engine.md), ADR-0020–0022); keempat kondisi A–D menjadi inti riset ([16](16-kerangka-eksperimen.md)). Klasifikator XAI-VD (SHAP/LIME) di §2–§4 tetap direncanakan sebagai pelengkap dan menunggu keputusan **D3**.

## 1. Peran AI di CyberNalar
AI **mengajukan**, manusia **memutuskan**. AI dipakai untuk tiga hal saja:
1. **Hipotesis triase**: apakah temuan alat kemungkinan positif benar atau palsu.
2. **Penjelasan**: fitur/token apa yang mendorong hipotesis tersebut (SHAP/LIME).
3. **Analisis berbasis bukti** (ADR-0021, merevisi ADR-0006): LLM menghasilkan hipotesis beserta bukti teramati, inferensi, rujukan, informasi yang hilang, dan keterbatasan; kutipan diperiksa engine dan hipotesis tanpa dasar bukti tidak diberi label. Hipotesis tidak pernah mengubah status validasi.

## 2. Integrasi model XAI-VD
Model tesis Anda menjadi plug-in `xaivd`:
- **Masukan**: potongan kode di sekitar lokasi temuan (jendela N baris, diambil dari repo lokal yang dideklarasikan di Engagement) + metadata temuan (CWE, rule, alat).
- **Keluaran**: label + skor + atribusi SHAP (dan LIME bila model mendukung).
- **Cakupan**: bahasa dan CWE yang dilatih model. Di luar itu → `Di luar cakupan model`, tidak ditebak.

Yang perlu Anda berikan untuk D3: arsitektur model (klasik/ML atau transformer), bahasa pemrograman, dataset pelatihan dan lisensinya, format artefak, serta metrik yang sudah ada di naskah tesis (CyberNalar tidak akan menulis ulang metrik tersebut; Lab akan mengukur ulang secara independen).

## 3. Pipeline hipotesis
```
Finding → ambil konteks kode (lokal) → ekstraksi fitur → model XAI-VD
       → kalibrasi skor (mis. temperature/isotonic, divalidasi di Lab)
       → ambang abstain → Hypothesis + Attribution
```
- **Abstain** bila skor terkalibrasi berada di zona ketidakpastian atau konteks kode tidak tersedia.
- **Ambang** dipilih di Lab pada data validasi, dicatat versinya, dan tidak diubah diam-diam.

## 4. Penyajian penjelasan
| Elemen | Tampilan |
|---|---|
| SHAP | Bar kontribusi fitur/token teratas (positif vs negatif), dengan nilai dasar model |
| LIME | Sorotan token pada potongan kode dengan bobot |
| Keterbatasan | Teks tetap: "Penjelasan menunjukkan apa yang dipakai model, bukan bukti bahwa kerentanan ada." |
| Kestabilan | Lab mengukur stabilitas atribusi (mis. variasi LIME antar-seed); bila tidak stabil, UI menandainya |

## 5. Baseline untuk perbandingan (Lab)
| ID | Metode | Catatan |
|---|---|---|
| B0 | Severity alat apa adanya | Tanpa AI |
| B1 | Aturan heuristik (mis. sanitizer dikenal, path uji) | Transparan penuh |
| B2 | ML klasik + SHAP (fitur metadata) | Pembanding ringan |
| M1 | XAI-VD + SHAP/LIME | Metode utama |
| L1 | Analisis LLM lokal (Ollama), tanpa RAG = kondisi B | Diimplementasikan; lihat [16](16-kerangka-eksperimen.md) |
| L1+RAG | Analisis LLM lokal dengan rujukan = kondisi C | Diimplementasikan |
| L2 | Sama dengan L1/L1+RAG via 9Router milik Anda | Opsional; data hanya dari dataset publik |

## 6. Yang tidak dilakukan AI
- Tidak menghasilkan exploit atau payload uji.
- Tidak mengubah status validasi.
- Tidak mengirim data keluar perangkat tanpa persetujuan proyek yang berlaku, profil redaksi, dan mode luring nonaktif (ADR-0013); kredensial tidak pernah disimpan plaintext.
