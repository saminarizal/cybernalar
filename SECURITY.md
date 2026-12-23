# Security Policy

## Melaporkan kerentanan
Jangan membuka issue publik untuk kerentanan. Gunakan **GitHub Security Advisories** (tab *Security → Report a vulnerability*) pada repositori ini.

## Versi yang didukung
| Versi | Didukung |
|---|---|
| 0.1.0-rc.2 (pra-rilis) | Ya, untuk pengujian; perbaikan masuk ke kandidat berikutnya |
| 0.1.0-rc.1 (pra-rilis) | Tidak; perbarui ke 0.1.0-rc.2 |
| Lebih lama | Tidak ada |

Paket rilis belum ditandatangani dengan sertifikat penerbit. Verifikasi checksum dan atestasi sesuai [docs/release/verify.md](docs/release/verify.md).

## Prinsip keamanan CyberNalar
- CyberNalar **tidak memindai** target; ia hanya membaca berkas hasil alat yang Anda jalankan sendiri dengan izin (ADR-0002).
- AI Engine hanya mendengarkan `127.0.0.1`, menolak request tanpa token sesi, dan memeriksa header `Host` (ADR-0010).
- Berkas impor diperlakukan sebagai masukan tidak tepercaya; rahasia (mis. dari Gitleaks) disamarkan saat impor (ADR-0009).
- Tidak ada telemetri. Data intel diperbarui hanya atas perintah pengguna, sebagai unduhan berkas lengkap (ADR-0005).
- Semua GitHub Action dipin ke commit SHA.

Rincian: [docs/07-keamanan-dan-privasi.md](docs/07-keamanan-dan-privasi.md).

## Untuk kontributor
- Jangan pernah meng-commit key, token, sertifikat, atau `.env`.
- Jangan meng-commit hasil pemindaian sistem nyata; fixture uji harus berasal dari proyek uji milik sendiri.
