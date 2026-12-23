# Laporan Benchmark Kinerja

> 2026-12-23 · Desktop: `PerformanceTests.Large_workspace_queries_reports_and_exports`, run CI `51348809216` (commit `1a2d20e`). Engine: `tests/test_performance.py`, run CI `51348891988` dan satu run lokal luring. Data mentah: [evidence/](evidence/) (`perf-*.json`). Satu pengukuran per lingkungan; tidak ada pengulangan, sehingga variasi antar-run tidak terkuantifikasi (run Linux sebelumnya, `51347462938`, memberi angka berbeda hingga sekitar 1,5×, mis. ekspor PDF 654 ms vs 972 ms).

## 1. Lingkungan
| Label | OS | Arsitektur | vCPU | Catatan |
|---|---|---|---|---|
| CI Linux | Ubuntu 26.04.1 LTS | x64 | 4 | GitHub ubuntu-latest |
| CI Windows | Windows 10.0.26100 | x64 | 4 | GitHub windows-latest |
| CI macOS | macOS 27.0.1 | Arm64 | 3 | GitHub xcode-27 |
| Lokal | Linux (kontainer) | x64 | 2 | Engine saja, tanpa jaringan luar |

## 2. Desktop: workspace 2.000 temuan (200 dikonfirmasi dengan bukti)
Waktu dinding (ms) per operasi; alokasi = byte terkelola yang dialokasikan selama operasi.

| Operasi | Linux | Windows | macOS |
|---|---|---|---|
| Sisip 2.000 temuan (satu transaksi, di luar aplikasi) | 414 | 221 | 384 |
| 200 catatan bukti + 200 keputusan Terkonfirmasi lewat layanan | 1.190 | 5.710 | 655 |
| Halaman daftar temuan (50) | 6,1 | 8,2 | 7,2 |
| Pencarian teks | 3,6 | 4,4 | 3,9 |
| Filter Terkonfirmasi | 6,2 | 5,5 | 7,4 |
| Snapshot ikhtisar | 24,4 | 29,4 | 11,7 |
| Pratinjau laporan (bangun 17 bagian) | 574 | 300 | 274 |
| Bekukan versi laporan | 409 | 311 | 326 |
| Ekspor PDF | 972 | 612 | 802 |
| Ekspor DOCX | 2.332 | 1.382 | 2.397 |
| Ekspor JSON | 131 | 120 | 139 |
| Ekspor CSV | 50 | 154 | 161 |

| Ukuran berkas / memori | Linux | Windows | macOS |
|---|---|---|---|
| PDF / DOCX / JSON / CSV (byte) | 1.785.794 / 136.529 / 3.536.475 / 339.955 | 1.526.933 / 136.517 / 3.653.814 / 339.955 | 1.525.840 / 136.527 / 3.536.481 / 339.955 |
| Alokasi ekspor PDF / DOCX (MB) | 67,8 / 165,4 | 66,1 / 156,0 | 65,6 / 164,5 |
| Puncak working set proses uji (MB) | 279 | 257 | tidak terukur (API mengembalikan 0 di macOS) |
| Heap terkelola sesudah GC penuh (MB) | 44,7 | 44,9 | 54,0 |

Uji yang sama memeriksa bahwa 2.000 nilai `password=rahasia-N` di deskripsi temuan tidak muncul di ekspor JSON dan CSV (lulus di ketiga OS).

## 3. Engine
| Operasi | CI Linux (4 vCPU) | CI Windows (4 vCPU) | Lokal luring (2 vCPU) |
|---|---|---|---|
| Parsing SARIF 20.000 hasil (4,3 MB), dengan tracemalloc | 4.277 ms, puncak 50,4 MB | 5.518 ms, 50,4 MB | 3.473 ms, 51,9 MB |
| TOPSIS bobot entropi, 5.000 temuan, dengan tracemalloc | 2.217 ms, 15,0 MB | 2.321 ms, 15,0 MB | 1.587 ms, 14,9 MB |
| TOPSIS + sensitivitas, n = 100 | 1.114 ms | 1.301 ms | 710 ms |
| n = 200 | 4.372 ms | 4.951 ms | 2.738 ms |
| n = 400 | 17.526 ms | 19.675 ms | 11.352 ms |
| RSS maksimum proses pytest | 300 MB | tidak diukur | 285 MB |

macOS engine: job CI masih antre saat laporan ini ditulis.

**Temuan.** Sensitivitas prioritas tumbuh ≈ 4× setiap kali n berlipat dua (kuadratik) di ketiga lingkungan; desktop menyalakannya secara bawaan (DEF-QA-07). Ukuran di atas 400 tidak diukur; tidak ada ekstrapolasi yang diklaim sebagai hasil.

## 4. Analisis AI (dari eksperimen, bukan benchmark aplikasi)
Lihat [experimental-evaluation-report](experimental-evaluation-report.md) §7: median 151,8 s (B) dan 226,8 s (C) per temuan dengan qwen3:4b di CPU runner GitHub 4 vCPU. Memori proses Ollama tidak terukur.

## 5. Keterbatasan
Runner CI berbagi perangkat keras dan bukan perangkat target (ThinkPad T470); angka bersifat indikatif. Waktu muat UI, waktu mulai aplikasi, dan memori aplikasi desktop yang berjalan tidak diukur. Tidak ada uji beban berkelanjutan atau uji kebocoran memori.
