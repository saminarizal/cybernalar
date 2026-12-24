# Dokumentasi Teknis CyberNalar 0.2.0

Folder ini menghimpun dokumentasi teknis CyberNalar 0.2.0 dalam 15 dokumen. Setiap dokumen menjelaskan keadaan yang **sudah diimplementasikan** di tag `v0.2.0` (commit `3641bd0`). Rencana yang belum diimplementasikan ditandai "belum tersedia". Rincian mendalam tetap berada di dokumen sumber yang dirujuk; dokumen di sini merangkum dan menautkannya, bukan menggandakannya.

| No | Dokumen | Isi utama |
|---|---|---|
| 01 | [Product Requirement Document](01-prd.md) | Masalah, pengguna, tujuan, lingkup, ukuran keberhasilan |
| 02 | [Software Requirement Specification](02-srs.md) | Kebutuhan fungsional dan non-fungsional berkode, status verifikasi |
| 03 | [Software Design Document](03-sdd.md) | Desain per lapisan dan per modul, keputusan desain |
| 04 | [System Architecture](04-arsitektur-sistem.md) | Komponen, proses, batas kepercayaan, alur data |
| 05 | [Database](05-basis-data.md) | Skema SQLite, migrasi, aturan integritas |
| 06 | [API dan IPC](06-api-ipc.md) | Endpoint engine lokal, kontrak IPC 1.3, model job |
| 07 | [UI/UX Design Guidelines](07-panduan-ui-ux.md) | Token, komponen, pola layar, aturan teks |
| 08 | [Security Assessment Methodology](08-metodologi-asesmen.md) | Alur asesmen berbasis impor, otorisasi, validasi, remediasi |
| 09 | [AI Model Documentation](09-model-ai.md) | Model, prompt, keluaran terstruktur, RAG, batasan |
| 10 | [Research Experiment](10-eksperimen-riset.md) | Kerangka A–D, dataset, prosedur, hasil, ancaman validitas |
| 11 | [Testing](11-pengujian.md) | Strategi uji, jumlah dan hasil uji 0.2.0, celah |
| 12 | [Installation Guide](12-instalasi.md) | Pemasangan pengguna dan build dari kode sumber |
| 13 | [Troubleshooting Guide](13-pemecahan-masalah.md) | Masalah pengguna dan pengembang |
| 14 | [Maintenance Guide](14-pemeliharaan.md) | Dependensi, migrasi, importer, rilis, situs |
| 15 | [Software License](15-lisensi.md) | Lisensi CyberNalar, merek, komponen dan konten pihak ketiga |

Dokumen pendamping:

- Laporan audit akhir: [../audit/final-audit-0.2.0.md](../audit/final-audit-0.2.0.md)
- Manual pengguna (HKI): berkas Word "Manual Pengguna CyberNalar 0.2.0", di luar repositori
- Catatan rilis: [../release/notes/v0.2.0.md](../release/notes/v0.2.0.md)
- Keputusan arsitektur: [../adr/](../adr/)

Bahasa: Indonesia. Antarmuka aplikasi berbahasa Inggris, sehingga nama layar dan tombol ditulis dalam bahasa Inggris.
