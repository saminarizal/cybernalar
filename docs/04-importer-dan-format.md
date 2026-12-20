# 04 — Importer dan Format Masukan

> Status: diperbarui 2026-12-20 · keputusan pengguna 2026-12-19: **hanya impor**, tanpa pemindaian (ADR-0002).
> Implementasi, evaluasi alat, dan tingkat dukungan: docs/14 dan ADR-0019.

## 1. Prinsip
- SARIF 2.1.0 (OASIS) adalah format kanonik pertama; adaptor khusus hanya bila format asli alat memuat informasi yang hilang di SARIF-nya.
- Setiap importer memiliki **fixture nyata** yang dihasilkan sendiri dari proyek uji (bukan disalin dari dokumentasi) dan uji regresi.
- Berkas impor diperlakukan sebagai **masukan tidak tepercaya** (ADR-0009).

## 2. Kelayakan format (diverifikasi 2026-12-19)
| Alat | Format yang direncanakan | Status | Catatan |
|---|---|---|---|
| SARIF generik | SARIF 2.1.0 JSON | **Tersedia (L1/L2)** | Banyak alat (CodeQL, KICS, Checkov, dll.) mengekspor SARIF |
| Semgrep CE / Opengrep | JSON + SARIF | **Tersedia (L3/L2)** | Engine LGPL-2.1; aturan Semgrep berlisensi *Semgrep Rules License v1.0* (hanya penggunaan internal). CyberNalar **hanya membaca hasil**, tidak mendistribusikan aturan |
| Bandit | JSON + SARIF | **Tersedia (L3/L2)** | Python SAST |
| Trivy | JSON + SARIF | **Tersedia (L3/L2)** | Lihat peringatan supply chain §4 |
| OSV-Scanner v2 | JSON + SARIF | **Tersedia (L3/L2)** | Ditambahkan 2026-12-20 (ADR-0019) |
| Gitleaks | JSON | Direncanakan | **Nilai rahasia disamarkan saat impor**; hanya hash + 4 karakter terakhir disimpan |
| ZAP by Checkmarx | Traditional JSON, SARIF (XML direncanakan) | **Tersedia (L3/L2)** | Add-on Report Generation menyediakan templat `sarif-json`, `traditional-json`, `traditional-xml` |
| Burp Suite | XML ekspor issue | Ditunda | Skema perlu diverifikasi dengan berkas nyata ❓ |
| Nessus / OpenVAS | XML/JSON | Ditunda | Fokus v1 adalah keamanan aplikasi |
| CycloneDX / VEX | JSON | Ditunda | Kandidat v1.1 untuk konteks SCA |

## 3. Normalisasi
- **Severity**: nilai asli disimpan; pemetaan ke `Kritis/Tinggi/Sedang/Rendah/Info` didokumentasikan per alat dalam tabel versi.
- **CWE**: diambil dari `taxa`/`properties` SARIF atau metadata alat; bila tidak ada, dibiarkan kosong (tidak ditebak).
- **Lokasi**: path dinormalkan relatif terhadap root repo yang dideklarasikan di Engagement.
- **Fingerprint** (direvisi ADR-0019): kunci korelasi ternormalisasi per jenis temuan (docs/14 §3), dicakup ke aset. `partialFingerprints` SARIF disimpan sebagai `tool_fingerprint` tetapi tidak dipakai sebagai identitas karena tidak konsisten lintas alat dan Semgrep CE mengosongkannya tanpa login.

## 4. Pelajaran supply chain: insiden Trivy Maret 2026
Pada 19 Maret 2026 rilis Trivy v0.69.4 dan tag `trivy-action`/`setup-trivy` disusupi pencuri kredensial (CVE-2026-33634 / GHSA-69fq-xp46-6x23). Implikasi untuk CyberNalar:
1. CyberNalar **tidak menjalankan** Trivy atau pemindai lain; ia hanya membaca berkas hasil.
2. Panduan pengguna merekomendasikan pin versi alat dan GitHub Action berdasarkan commit SHA.
3. Pipeline CI CyberNalar sendiri mem-pin semua Action ke SHA (ADR-0009).

## 5. Batas parsing (default, dapat diubah)
| Batas | Nilai awal |
|---|---|
| Ukuran berkas | 200 MB |
| Jumlah hasil per berkas | 500.000 |
| Waktu parsing | 120 dtk per berkas |
| XML | DTD/entitas eksternal dimatikan (cegah XXE) |
| Arsip ZIP | Tidak didukung di MVP (cegah zip bomb) |
