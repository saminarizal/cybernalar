# 04 — Importer dan Format Masukan

> Status: Draft Phase 0 · keputusan pengguna 2026-12-19: **hanya impor**, tanpa pemindaian (ADR-0002)

## 1. Prinsip
- SARIF 2.1.0 (OASIS) adalah format kanonik pertama; adaptor khusus hanya bila format asli alat memuat informasi yang hilang di SARIF-nya.
- Setiap importer memiliki **fixture nyata** yang dihasilkan sendiri dari proyek uji (bukan disalin dari dokumentasi) dan uji regresi.
- Berkas impor diperlakukan sebagai **masukan tidak tepercaya** (ADR-0009).

## 2. Kelayakan format (diverifikasi 2026-12-19)
| Alat | Format yang direncanakan | Status | Catatan |
|---|---|---|---|
| SARIF generik | SARIF 2.1.0 JSON | MVP | Banyak alat (CodeQL, KICS, Checkov, dll.) mengekspor SARIF |
| Semgrep CE / Opengrep | JSON + SARIF | MVP | Engine LGPL-2.1; aturan Semgrep berlisensi *Semgrep Rules License v1.0* (hanya penggunaan internal). CyberNalar **hanya membaca hasil**, tidak mendistribusikan aturan |
| Bandit | JSON | MVP | Python SAST |
| Trivy | JSON | MVP | Lihat peringatan supply chain §4 |
| Gitleaks | JSON | MVP | **Nilai rahasia disamarkan saat impor**; hanya hash + 4 karakter terakhir disimpan |
| ZAP by Checkmarx | Traditional JSON/XML, SARIF | MVP | Add-on Report Generation menyediakan templat `sarif-json`, `traditional-json`, `traditional-xml` |
| Burp Suite | XML ekspor issue | Ditunda | Skema perlu diverifikasi dengan berkas nyata ❓ |
| Nessus / OpenVAS | XML/JSON | Ditunda | Fokus v1 adalah keamanan aplikasi |
| CycloneDX / VEX | JSON | Ditunda | Kandidat v1.1 untuk konteks SCA |

## 3. Normalisasi
- **Severity**: nilai asli disimpan; pemetaan ke `Kritis/Tinggi/Sedang/Rendah/Info` didokumentasikan per alat dalam tabel versi.
- **CWE**: diambil dari `taxa`/`properties` SARIF atau metadata alat; bila tidak ada, dibiarkan kosong (tidak ditebak).
- **Lokasi**: path dinormalkan relatif terhadap root repo yang dideklarasikan di Engagement.
- **Fingerprint**: `partialFingerprints` SARIF bila ada; jika tidak, hash dari (rule, path, potongan kode ternormalkan).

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
