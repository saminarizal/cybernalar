# 07 — Keamanan dan Privasi CyberNalar

> Status: Draft Phase 0 · aplikasi keamanan harus lebih ketat dari data yang ditanganinya

## 1. Aset yang dilindungi
Hasil pemindaian (memetakan kelemahan sistem klien), potongan kode sumber, rahasia yang bocor (dari Gitleaks), catatan otorisasi, kunci API opsional, model dan paket intel.

## 2. Model ancaman ringkas (STRIDE)
| Ancaman | Contoh | Mitigasi |
|---|---|---|
| Spoofing | Proses lokal lain memanggil engine | Loopback + token per sesi + cek `Host` (ADR-0010) |
| Tampering | Paket intel/model diganti | SHA-256 + tanda tangan; verifikasi sebelum muat |
| Tampering | Berkas impor berbahaya (XXE, JSON raksasa) | Parser terisolasi, batas ukuran/waktu, DTD mati (ADR-0009) |
| Repudiation | Status diubah tanpa jejak | Audit log berantai hash, alasan wajib |
| Information disclosure | Kode/temuan terkirim ke internet | Mode luring default; tidak ada telemetri; kueri intel lewat snapshot massal (ADR-0005) |
| Information disclosure | Rahasia tersimpan polos | Redaksi saat impor; hanya hash + 4 karakter akhir |
| Information disclosure | Laporan bocor | Opsi ekspor terenkripsi (PDF/ZIP ber-sandi) — *Should* |
| DoS | Berkas 5 GB | Batas dan pembatalan |
| Elevation | Plug-in pihak ketiga | Tidak didukung di v1 |
| Prompt injection | Komentar kode berisi instruksi untuk LLM | LLM hanya untuk narasi; label diputuskan model deterministik + manusia |

## 3. Data at rest
- Status 0.2.0: satu basis data per workspace (`<workspace>/workspace.db`, SQLite WAL) beserta salinan berkas ber-hash di folder workspace. Engine tidak punya basis data sendiri. Basis data **tidak dienkripsi**; folder dibuat dengan izin akses untuk akun pengguna, dan cadangan dapat dienkripsi AES-256-GCM. Keputusan enkripsi saat disimpan masih terbuka (AUD-07).
- Status 0.2.0: kunci API penyedia jarak jauh hanya di memori proses selama aplikasi terbuka (`SessionSecretStore`), tidak pernah ditulis ke disk. Penyimpanan di Windows Credential Manager atau macOS Keychain (ADR-0015) belum diimplementasikan.

## 4. Penggunaan yang diotorisasi
- Setiap impor wajib memilih Engagement yang aktif (tanggal berlaku) dengan catatan otorisasi.
- Temuan DAST yang URL-nya di luar cakupan Engagement ditandai `Di luar cakupan` dan diperingatkan.
- Sejak branch 0.3.0 (ADR-0025) CyberNalar dapat menjalankan alat pemindai resmi. Gerbangnya: asesmen aktif, otorisasi aktif untuk jenis asesmen, aturan *include* yang cocok dengan target, tidak cocok dengan aturan *exclude*, dan untuk target web izin jaringan proyek yang dinyalakan pengguna. Engine memeriksa ulang host target terhadap daftar host yang diizinkan.
- Pemindaian web hanya pasif: ZAP spider + pemindaian pasif (tanpa active scan), Nuclei tanpa template bertag `intrusive`, `dos`, `fuzz`, `bruteforce`, `sqli`, `xss`, `rce`, dan sejenisnya, tanpa interactsh, dengan batas laju. Tidak ada uji kredensial atau eksploitasi. Gitleaks selalu dijalankan dengan `--redact`.
- Setiap proses alat dicatat di `scan_runs` dan `audit_logs` (alat, versi, SHA-256 rilis, target, host yang boleh dihubungi, kode keluar).

## 5. Supply chain pengembangan
- Semua GitHub Action di-pin ke commit SHA (pelajaran insiden Trivy, Maret 2026).
- Alat pemindai tidak dibundel. Versi, alamat, ukuran, dan SHA-256 rilis resmi dipatok di `engines/security/app/tools/manifest.json` (dibuat workflow `scanner-tools` dari berkas checksum resmi dan tanda tangan cosign Opengrep). Unduhan hanya mengikuti pengalihan ke host GitHub; berkas yang tidak cocok dihapus dan tidak dijalankan; arsip diekstrak tanpa path keluar folder dan tanpa tautan keluar arsip.
- Dependensi dikunci (`packages.lock.json`, `uv.lock`/`requirements` ber-hash).
- SBOM CycloneDX untuk setiap rilis; installer disertai checksum.
- Model hanya format aman (safetensors/ONNX/joblib dari sumber sendiri; pickle eksternal ditolak).

## 6. Privasi
- Tidak ada akun, tidak ada telemetri, tidak ada analitik. Proses alat dijalankan dengan lingkungan yang dibersihkan, `HOME` terpisah, telemetri Trivy dimatikan, dan ZAP dengan `-silent`.
- Tiga izin jaringan per proyek, semuanya mati secara bawaan: unduhan alat dan data alat (rilis GitHub, basis data Trivy, template Nuclei); kueri OSV-Scanner ke `api.osv.dev` (mengirim nama dan versi paket); lalu lintas ke host target yang diotorisasi.
- Pembaruan paket intel bersifat opt-in, mengunduh berkas lengkap (bukan kueri per-CVE) sehingga daftar CVE pengguna tidak terkirim.
- Penghapusan data: pengguna dapat menghapus seluruh Engagement beserta artefaknya (audit log ikut terhapus bersama Engagement tersebut, dengan konfirmasi).
