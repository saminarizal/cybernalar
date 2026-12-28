# ADR-0026 — Uji ketahanan (resilience testing) dengan circuit breaker wajib

- **Status:** Accepted (2026-12-28, keputusan pengguna). Memperluas ADR-0025 (pemindaian otomatis).
- **Konteks:** Pengguna meminta kemampuan menguji ketahanan aplikasi terhadap lonjakan trafik (sering disebut "uji ketahanan DDoS"): mengukur kapasitas, mendeteksi tidak adanya rate limiting/timeout, lalu menjelaskan dan melaporkan. Kebutuhannya aktif dan dieksekusi, bukan sekadar pemeriksaan konfigurasi pasif. Batas yang disepakati: target terverifikasi milik sendiri atau berizin, batas kapasitas, batas durasi, dan penghentian otomatis.

## Keputusan

1. **Modul ini mengukur dan menghentikan di titik tekanan, bukan melumpuhkan.** CyberNalar menjalankan uji beban bertahap berupa permintaan HTTP(S) yang sah ke satu URL dalam cakupan, mencatat latency, throughput, error rate, dan respons 429, lalu berhenti di plafon, di batas durasi, atau saat **circuit breaker** memicu. Modul tidak pernah mempertahankan kondisi tak-berfungsi.
2. **Circuit breaker tidak dapat dimatikan.** Uji berhenti otomatis segera setelah target menunjukkan tekanan nyata: error rate melewati ambang (bawaan 50%) atau p95 latency melewati kelipatan baseline (bawaan 5×). Ambang yang dicapai dilaporkan sebagai "titik degradasi kapasitas". Tidak ada opsi UI, konfigurasi, atau API untuk melepas circuit breaker, caps, atau batas durasi.
3. **Tidak dibangun:** trafik serangan volumetrik, amplifikasi/refleksi, spoofing IP, pembuatan paket mentah (layer 3/4), koordinasi terdistribusi/botnet, dan penahanan koneksi tak-terbatas yang bertujuan menghabiskan sumber daya. Modul bekerja di layer HTTP, dari satu asal (komputer pengguna), dengan permintaan yang sah.
4. **Gerbang sama dengan pemindaian (ADR-0025):** asesmen aktif, otorisasi aktif, aturan cakupan *include* yang cocok dengan host target, bukan aturan *exclude*, dan izin jaringan proyek. Tambahan: izin **uji ketahanan** per proyek yang terpisah dan mati secara bawaan, karena uji ini membangkitkan beban nyata. Engine menolak host di luar daftar yang diizinkan.
5. **Batas keras (tidak dapat dilampaui dari UI/API):** laju ≤ 200 permintaan/detik, konkurensi ≤ 200, durasi ≤ 900 detik, probe koneksi lambat ≤ 100 koneksi ditahan ≤ 30 detik. Tombol berhenti dan pembatalan dihormati setiap langkah.
6. **Probe koneksi dan timeout** membuka sejumlah koneksi lambat berbatas (≤ 100) dan menahannya singkat untuk memeriksa **keberadaan** timeout dan batas koneksi server, lalu berhenti di cap. Ini memeriksa apakah perlindungan ada, bukan menghabiskan pool koneksi.
7. **Pengukuran sumber daya:** metrik sisi klien selalu dicatat (latency, throughput sebagai proksi bandwidth, error rate, 429, koneksi yang diterima). CPU/RAM target hanya terbaca untuk target localhost bila `psutil` tersedia; untuk target jarak jauh, CPU/RAM memerlukan agen di target dan tidak diukur — ini dinyatakan jujur, tidak dikarang.
8. **Hasil masuk jalur temuan yang sama (ADR-0019, ADR-0025):** keluaran ditulis sebagai `resilience-json`, diimpor oleh `ResilienceJsonImporter` menjadi temuan "web" (mis. "tidak ada rate limiting sampai N req/detik", "latency terdegradasi K× pada N req/detik", "tidak ada timeout koneksi idle", "tidak ada batas koneksi"), lalu diprioritaskan TOPSIS, dianalisis AI (hipotesis untuk ditinjau), dan masuk laporan. **Validasi mitigasi** dilakukan dengan menjalankan ulang: riwayat temuan menandai yang baru, yang hilang, dan yang muncul lagi.
9. **Pencatatan:** setiap proses dicatat di `scan_runs` dan `audit_logs` (target, host yang diizinkan, parameter, kode keluar, durasi).

## Konsekuensi

- (+) Pengguna dapat mengukur kapasitas dan menemukan perlindungan yang hilang pada aplikasi sendiri, dengan penjelasan dan rekomendasi, tanpa alat serangan terpisah.
- (+) Desain "berhenti di tekanan" melindungi target: uji melaporkan ambang alih-alih menyebabkan outage.
- (−) Bukan pengganti uji beban skala produksi (k6/JMeter terdistribusi); dari satu asal dan dengan caps, hasilnya indikatif.
- (−) CPU/RAM target jarak jauh tidak terukur tanpa agen; modul jujur menyatakan batas ini.
- (−) Uji aktif terhadap target berizin tetap berisiko mengganggu layanan sesaat; circuit breaker, caps, durasi, dan tombol berhenti adalah mitigasinya, dan izin proyek yang terpisah memaksa keputusan sadar.
