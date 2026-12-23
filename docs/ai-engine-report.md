# Laporan — AI Intelligence Engine CyberNalar

> Tanggal: 2026-12-20 · Branch: `feat/ai-engine` (dari `feat/security-engine`) · Kontrak IPC 1.2 · Engine 0.3.0 · Migrasi 0003
> Belum di-merge ke `main`. PR #3 (`feat/avalonia-desktop`) dan `feat/security-engine` juga belum di-merge.

## 1. Ringkasan
Komponen riset utama CyberNalar dibangun dari engine sampai layar desktop: analisis LLM berbasis bukti (lokal secara default), basis pengetahuan RAG berversi dan berlisensi, prioritas kontekstual TOPSIS dengan baseline, tinjauan manusia yang diaudit, dan kerangka eksperimen A–D yang berjalan di CI. Tidak ada jalur kode dari keluaran AI ke status validasi. Hasil eksperimen ada di §6 dan hanya memuat angka dari eksekusi tercatat.

Keputusan Anda yang dipakai: A–D inti, XAI-VD pelengkap; benchmark publik; Ollama lokal di CI ditambah skrip laptop, 9Router opsional; TOPSIS kandidat, `prio-v1` baseline.

## 2. Yang dibangun
| Bagian | Isi | Dokumentasi |
|---|---|---|
| Integrasi model | Ollama (bawaan `qwen3:4b`, `think=false`, `num_ctx` 8192), OpenAI-compatible, 9Router; deteksi model, uji koneksi, keluaran JSON berskema, validasi Pydantic, satu percobaan perbaikan, batas waktu, batas ukuran respons, kelas lokalitas, persetujuan + redaksi untuk jarak jauh, kredensial lewat header | [15](15-ai-intelligence-engine.md) §3 |
| Analisis keamanan | Penjelasan temuan, analisis bukti, korelasi dua temuan, identifikasi kemungkinan FP (hipotesis), usulan CWE, rujukan, remediasi, ringkasan asesmen; lima bagian terpisah; grounding pasca-model | [15](15-ai-intelligence-engine.md) §4, ADR-0021 |
| RAG | Ingest 6 sumber berlisensi + dokumen pengguna, metadata, chunking, embedding lokal, BM25 + dense + RRF, rujukan sumber@versi, snapshot dan diff, pembaruan (diblok saat luring), evaluasi retrieval | [15](15-ai-intelligence-engine.md) §5, [10](10-sumber-data-eksternal.md) §5, ADR-0020 |
| Prioritas | 4 kriteria tak tumpang-tindih, TOPSIS/`prio-v1`/severity saja, bobot sama/entropi/AHP/kustom, imputasi, OAT, Monte Carlo, rank reversal, penjelasan per temuan, severity terpisah | [06](06-prioritisasi.md), ADR-0022 |
| Human-in-the-loop | Tinjauan analisis (terima/tolak/revisi, catatan wajib, per butir), keputusan validasi mencatat analisis yang terlihat, riwayat versi analisis, jejak audit | [15](15-ai-intelligence-engine.md) §7 |
| Eksperimen | Dataset OWASP Benchmark Python (dipin), kondisi B/C, evaluasi triase/peringkat/grounding/retrieval, McNemar, bootstrap, uji sumber daya, workflow CI | [16](16-kerangka-eksperimen.md) |
| Desktop | Layar 15 Analis AI, 16 Tinjauan validasi, 17 Basis Pengetahuan, 22 Model AI; tab Penjelasan AI di detail temuan | — |

## 3. Pengujian
- Engine Python: 128 tes (penyedia palsu lewat `httpx.MockTransport`, grounding, redaksi, prompt injection, KB, TOPSIS terhadap `pymcdm`, sensitivitas, API, lab), ruff, format, mypy strict; CI di Linux, Windows, macOS.
- .NET: tes layanan AI dengan engine rekaman (versi, rujukan, grounding tanpa label, persetujuan dan kredensial hanya di header, tinjauan beraudit, antrean prioritas, kesetaraan aturan lokalitas dengan engine) dan satu tes lintas proses dengan engine Python sungguhan serta server pengganti Ollama di 127.0.0.1 (analisis, impor dokumen ke KB, rujukan berversi, TOPSIS). Tes ini dan penyusunannya menemukan dua bug yang diperbaiki: kategori berkas `kb` tidak diizinkan di penyimpan konten, dan deteksi PDF berdasarkan ekstensi (berkas workspace tidak berekstensi).
- Skema DB: `tools/db/test_schema.py` (migrasi 0003 mempertahankan baris AI lama, trigger append-only, kolom kekritisan aset).
- UI headless: navigasi ke semua modul yang dibangun, screenshot 3 ukuran × 2 tema termasuk layar 15/16/17/22, dibandingkan dengan Figma.
- Bug lama yang ikut diperbaiki: dua keputusan validasi dalam milidetik yang sama dapat terurut salah (tes `ImportPipelineTests` gagal sesekali di macOS); keputusan baru kini selalu ≥1 ms setelah sebelumnya.

## 4. Perbandingan dengan Figma
Tata letak, komponen, dan teks layar 15/16/17/22 mengikuti frame yang disetujui, dengan penyesuaian isi yang dicatat (tidak mendesain ulang komponen): blok "Keyakinan model" dan "Faktor SHAP" pada 15 diganti bagian berbasis bukti karena belum ada klasifikator yang menghasilkan skor terkalibrasi; urutan 16 memakai peringkat prioritas; kartu KEV/EPSS pada 17 belum memiliki data sehingga kartu menampilkan sumber RAG yang benar-benar ada; kartu "Penyedia aktif" ditambahkan di 22.

## 5. Batasan
- Kredensial jarak jauh hanya di memori sesi; penyimpan rahasia OS (ADR-0015) belum dibangun.
- XAI-VD (SHAP/LIME) belum terpasang.
- KEV/EPSS belum dimuat; CVSS belum disimpan; kekritisan aset belum dapat diisi dari dialog aset (kolom DB ada).
- AHP/kustom belum dapat diatur dari aplikasi; ringkasan asesmen dan tinjauan korelasi belum memiliki tombol UI.
- Windows/macOS hanya diuji di CI, belum manual.
- Pengukuran sumber daya di laptop Anda belum dilakukan (perintah di [15](15-ai-intelligence-engine.md) §8).
- Benchmark sintetis, GPL, dan mungkin pernah dilihat model; kekritisan aset konstan sehingga manfaat kriteria itu belum teruji.

## 6. Hasil eksperimen
Eksekusi 2026-12-20 (`qwen3:4b`, OWASP Benchmark Python, 309 unit berlabel; rincian dan CI di [16](16-kerangka-eksperimen.md) §7):
- **B (LLM)** menyaring 29 dari 118 FP dan kehilangan 13 dari 191 TP; berbeda signifikan dari A (McNemar p = 0,0195).
- **C (LLM + RAG)** hanya menyaring 7 FP dan kehilangan 2 TP; tidak berbeda signifikan dari A (p = 0,180) maupun B (p = 0,126). RAG menaikkan validitas kutipan (0,83 → 0,98) dan membuat 97% remediasi berujukan, tetapi tidak memperbaiki triase.
- **D (prioritas)**: TOPSIS dan `prio-v1` sama-sama menaikkan AP atas severity saja (+0,040, CI [0,010; 0,076]); hipotesis AI tidak menambah AP.
- Latensi CPU median 2,5–4 menit per analisis; ukur ulang di laptop sebelum dipakai interaktif.
