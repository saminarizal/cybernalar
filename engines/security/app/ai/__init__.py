"""AI Intelligence Engine: penyedia model, analisis terstruktur berbasis bukti, dan pemeriksaan grounding.

Prinsip (ADR-0004, ADR-0006 rev., ADR-0020):
- Keluaran AI adalah hipotesis dan narasi; tidak pernah mengubah status validasi.
- Data impor (kode, laporan alat, dokumen) diperlakukan sebagai data tidak tepercaya.
- Setiap klaim harus menunjuk bukti (E*) atau rujukan (R*) yang benar-benar diberikan ke model.
"""
