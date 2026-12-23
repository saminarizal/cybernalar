# Dokumentasi QA CyberNalar

| Dokumen | Isi |
|---|---|
| [Rencana uji](test-plan.md) | Tujuan, ruang lingkup, jenis uji, kriteria, lingkungan, risiko |
| [Kasus uji](test-cases.md) | Katalog TC-xxx dan uji otomatis yang menjalankannya |
| [Laporan eksekusi](test-execution-report.md) | Hasil per OS, skenario gagal, aksesibilitas, keamanan |
| [Matriks keterlacakan](traceability-matrix.md) | REQ-01…24 → kasus uji → status |
| [Register cacat](defect-register.md) | DEF-QA-01…13 dan dugaan yang ditolak |
| [Evaluasi eksperimental A–D](experimental-evaluation-report.md) | Klasifikasi, retrieval, peringkat, efisiensi, ablasi, kesalahan, validitas |
| [Evaluasi usabilitas](usability-evaluation-report.md) | Heuristik (9 temuan), status uji tugas dan SUS |
| [Benchmark kinerja](performance-benchmark-report.md) | Desktop 2.000 temuan di 3 OS; engine |
| [Checklist penerimaan rilis](release-acceptance-checklist.md) | Keputusan: belum siap dirilis |
| [Instrumen](instruments/) | Skenario T1–T9, protokol sesi, templat CSV |
| [Bukti](evidence/) | Keluaran mentah: hasil per uji, benchmark, aksesibilitas, kontras, Bandit, Semgrep, pip-audit, JUnit luring |

Alat: `tools/qa/trx_summary.py` (ringkas TRX di CI), `tools/qa/contrast.py` (kontras WCAG), `tools/qa/sus_score.py` (skor SUS dan metrik tugas), `engines/security/lab/extended.py` (metrik riset lanjutan).
