# Memasang CyberNalar di macOS

**Persyaratan:** macOS 15 (Sequoia) atau lebih baru. Ada dua paket: Apple Silicon (`macos-arm64`) untuk Mac dengan chip M, dan Intel (`macos-x64`). Pilih yang sesuai dengan Mac Anda (menu Apple > About This Mac > Chip/Processor).

> **Penting:** CyberNalar 0.1.0-rc.1 **belum ditandatangani dengan Developer ID dan belum dinotarisasi Apple**. Paket hanya memiliki tanda tangan ad-hoc. macOS akan menolak membukanya pertama kali. Pasang hanya bila Anda telah memverifikasi checksum (lihat `verify.md` / halaman Unduhan).

## Memasang
1. Verifikasi berkas unduhan: `shasum -a 256 CyberNalar-<versi>-macos-<arch>.dmg`, lalu cocokkan dengan `SHA256SUMS.txt` dari halaman rilis.
2. Buka DMG, seret **CyberNalar** ke folder **Applications**.
3. Buka CyberNalar dari Applications. macOS menampilkan peringatan bahwa aplikasi tidak dapat diverifikasi; tutup peringatan itu.
4. Buka **System Settings > Privacy & Security**, gulir ke bawah, klik **Open Anyway** untuk CyberNalar, lalu klik **Open** pada peringatan berikutnya. Langkah ini diperlukan sekali; setelahnya aplikasi dapat dibuka seperti biasa.

Langkah 4 mengikuti panduan Apple "Open apps safely on your Mac" (support.apple.com/102445). Bila Mac Anda dikelola organisasi, kebijakan MDM dapat melarang pengecualian ini.

## Penggunaan pertama
Aplikasi menampilkan layar pembuka, lalu membantu membuat workspace. Semua data tersimpan di Mac Anda:
- data aplikasi, preferensi, log, dan laporan crash lokal: `~/Library/Application Support/CyberNalar/`
- workspace: di folder bawaan di atas atau di folder yang Anda pilih.

Engine analisis (Python) sudah termasuk di dalam aplikasi; tidak perlu memasang Python. Fitur analisis AI memerlukan model lokal (misalnya Ollama) yang Anda pasang sendiri.

## Menghapus
1. Tutup CyberNalar, lalu seret `CyberNalar.app` dari Applications ke Trash.
2. Data Anda **tidak** ikut terhapus. Untuk menghapusnya juga (tidak dapat dibatalkan; buat cadangan dulu bila perlu), hapus folder `~/Library/Application Support/CyberNalar/` dan folder workspace lain yang Anda buat.
