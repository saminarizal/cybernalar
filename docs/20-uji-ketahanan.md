# 20 — Uji ketahanan (resilience testing)

Status: dalam pengembangan di branch `feat/auto-scan`, belum dirilis. Keputusan: [ADR-0026](adr/0026-uji-ketahanan-dengan-circuit-breaker.md). Kontrak IPC 1.4, migrasi `0007_resilience_format`.

Modul ini **mengukur dan menjelaskan** ketahanan aplikasi web Anda sendiri terhadap lonjakan trafik, lalu **berhenti di titik tekanan**. Ia bukan alat serangan: tidak ada flood volumetrik, amplifikasi, spoofing, paket mentah, atau koordinasi terdistribusi. Semua permintaan sah, dari satu asal, di layer HTTP, ke satu URL dalam cakupan yang diotorisasi.

## 1. Yang dilakukan

| Tahap | Keterangan |
|---|---|
| Baseline | Beberapa permintaan tunggal untuk mengukur p95 latency dan memastikan target menjawab. |
| Ramp bertahap | Laju dinaikkan dari `start_rps` ke `max_rps` dengan langkah `step_rps`, tiap langkah `step_seconds`, konkurensi dibatasi. Per langkah: latency p50/p95/p99, throughput, error rate, jumlah 429. |
| Circuit breaker | **Tidak dapat dimatikan.** Berhenti otomatis saat error rate > ambang (bawaan 50%) atau p95 > baseline × kelipatan (bawaan 5×). Ambang yang dicapai dilaporkan sebagai titik degradasi kapasitas. |
| Probe koneksi | Membuka koneksi lambat berbatas (≤ 100) dan menahannya singkat (≤ 30 detik) untuk memeriksa **keberadaan** timeout dan batas koneksi server, lalu berhenti di cap. |
| Temuan | Ditulis sebagai `resilience-json`, diimpor jalur temuan biasa, diprioritaskan TOPSIS, dianalisis AI (hipotesis), dan masuk laporan. |

## 2. Batas keselamatan (keras, tidak dapat dilampaui dari UI/API)

- Laju ≤ 200 permintaan/detik, konkurensi ≤ 200, durasi ≤ 900 detik.
- Probe koneksi ≤ 100 koneksi, ditahan ≤ 30 detik.
- Circuit breaker hanya boleh dibuat **lebih ketat**, tidak pernah dilonggarkan atau dimatikan.
- Tombol berhenti dan pembatalan dihormati setiap langkah; batas waktu per permintaan 10 detik.
- Gerbang sama dengan pemindaian (ADR-0025): asesmen aktif, otorisasi aktif, aturan *include* yang cocok dengan host target, bukan *exclude*. Tambahan: izin **uji ketahanan** per proyek, mati secara bawaan, karena uji ini membangkitkan beban nyata. Engine menolak host di luar daftar yang diizinkan.

## 3. Temuan yang dihasilkan

| Id | Kapan | Tingkat |
|---|---|---|
| `resilience.no_rate_limiting` | Tidak ada HTTP 429 sampai `max_rps` | medium |
| `resilience.rate_limiting_present` | 429 muncul (throttling aktif) | info |
| `resilience.capacity_degradation` | Circuit breaker memicu pada N req/detik | low |
| `resilience.no_idle_timeout` | Koneksi lambat ditahan penuh tanpa ditutup server | low |

## 4. Batasan yang dinyatakan jujur

- **CPU/RAM target jarak jauh tidak diukur.** Mengukurnya butuh agen di target. Modul mencatat metrik sisi klien (latency, throughput sebagai proksi bandwidth, error rate, 429, koneksi yang diterima). Untuk target localhost, CPU/RAM lokal dapat dibaca bila `psutil` tersedia.
- **Bukan pengganti uji beban skala produksi.** Dari satu asal dan dengan caps, hasilnya indikatif, bukan angka kapasitas produksi penuh.
- **Validasi mitigasi** dilakukan dengan menjalankan ulang: riwayat temuan menandai yang baru, yang hilang, dan yang muncul lagi.

## 5. Yang sengaja tidak dibangun

Flood volumetrik, amplifikasi/refleksi, spoofing IP, paket layer 3/4 mentah, koordinasi terdistribusi/botnet, dan penahanan koneksi tak-terbatas untuk menghabiskan sumber daya. Desain "berhenti di tekanan" adalah yang membedakan uji ketahanan dari serangan.

## 6. Bukti uji

`engines/security/tests/test_resilience.py`: gerbang host dan izin, batas keras tidak dapat dilampaui, circuit breaker tidak dapat dilonggarkan, target sehat menghasilkan temuan "no rate limiting" dan terimpor, circuit breaker berhenti pada target yang gagal, dan payload sesuai skema IPC. Target uji adalah server HTTP lokal sementara di 127.0.0.1.
