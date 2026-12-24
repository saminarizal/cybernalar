# 04 — Importer dan Format Masukan

> Status: diperbarui 2026-12-24 (importer 0.2.0, docs/18) · keputusan pengguna 2026-12-19: **hanya impor**, tanpa pemindaian (ADR-0002).
> Implementasi, evaluasi alat, dan tingkat dukungan: docs/14, docs/18, dan ADR-0019.

## 1. Prinsip
- SARIF 2.1.0 (OASIS) adalah format kanonik pertama; adaptor khusus hanya bila format asli alat memuat informasi yang hilang di SARIF-nya.
- Setiap importer memiliki **fixture nyata** yang dihasilkan sendiri dari proyek uji (bukan disalin dari dokumentasi) dan uji regresi.
  **Pengecualian 0.2.0:** Burp Suite dan Nessus diuji dengan contoh ekspor publik dari suite uji DefectDojo
  (BSD-3-Clause) karena pemindai Burp hanya di edisi Professional dan Nessus Essentials butuh kode aktivasi akun.
  Contoh itu berasal dari target dan versi alat lain dan sebagian sudah disunting DefectDojo; importer-nya dinyatakan L2,
  bukan L3, sampai ada ekspor dari pemindaian sendiri (docs/18). OpenVAS sudah L3: selain contoh publik, diuji dengan
  pemindaian sendiri di CI terhadap vulnlab-portal (run 51513249168, fixture `openvas-ci`).
- Berkas impor diperlakukan sebagai **masukan tidak tepercaya** (ADR-0009).

## 2. Format yang didukung (diperbarui 2026-12-24)
| Alat | Format | Status | Catatan |
|---|---|---|---|
| SARIF generik | SARIF 2.1.0 JSON | **Tersedia (L1/L2)** | Profil: Semgrep, Bandit, Trivy, OSV-Scanner, ZAP, Checkov, KICS, Hadolint, Gitleaks; alat lain (mis. CodeQL) L1 |
| Semgrep CE / Opengrep | JSON + SARIF | **Tersedia (L3/L2)** | Engine LGPL-2.1; aturan Semgrep berlisensi *Semgrep Rules License v1.0*. CyberNalar **hanya membaca hasil** |
| Bandit | JSON + SARIF | **Tersedia (L3/L2)** | Python SAST |
| CodeQL | SARIF | **Tersedia (L1)** | Lisensi CLI: riset akademik dan kode open source saja |
| Trivy | JSON + SARIF | **Tersedia (L3/L2)** | Lihat peringatan supply chain §4 |
| OSV-Scanner v2 | JSON + SARIF | **Tersedia (L3/L2)** | ADR-0019 |
| Grype | JSON (+ SARIF, CycloneDX) | **Tersedia (L3)** | Severity asli; KEV/EPSS di data mentah |
| pip-audit | JSON | **Tersedia (L3)** | Tanpa severity dari alat |
| npm audit | JSON `auditReportVersion` 2 | **Tersedia (L3)** | v1 (npm 6) tidak didukung |
| Gitleaks | JSON + SARIF | **Tersedia (L3)** | **Nilai rahasia disamarkan saat impor**, juga tanpa `--redact` |
| Checkov | SARIF | **Tersedia (L2)** | JSON tidak didukung |
| KICS | JSON + SARIF | **Tersedia (L3/L2)** | |
| Hadolint | JSON + SARIF | **Tersedia (L3/L2)** | |
| ModelScan | JSON | **Tersedia (L3)** | Berkas model ML |
| ModelAudit | JSON + SARIF | **Tersedia (L3)** | Pengganti picklescan (tanpa keluaran mesin) |
| ZAP by Checkmarx | Traditional JSON, SARIF | **Tersedia (L3/L2)** | XML ZAP belum didukung |
| Nuclei | JSON Lines | **Tersedia (L3)** | Disarankan `-omit-raw`; header otorisasi disamarkan |
| promptfoo | JSON hasil eval (v3) | **Tersedia (L3)** | Laporan red-team belum didukung |
| garak | hitlog JSON Lines | **Tersedia (L2)** | Pin versi garak; `report.jsonl` tidak diimpor |
| CycloneDX | JSON 1.4–1.7 (SBOM/VDR/VEX) | **Tersedia (L2)** | Pernyataan VEX dicatat, tidak mengubah validasi analis |
| Burp Suite Professional | XML ekspor isu | **Tersedia (L2, contoh publik)** | Request/response didekode, header sensitif disamarkan |
| Nessus | `.nessus` (NessusClientData_v2) | **Tersedia (L2, contoh publik)** | |
| OpenVAS / Greenbone | XML laporan | **Tersedia (L3)** | Pemindaian sendiri di CI dan contoh publik |
| OWASP Dependency-Check | JSON + SARIF | **Tersedia (L3/L1)** | Butuh kunci API NVD gratis saat memindai |
| PyRIT | — | **Tidak didukung** | PyRIT 1.2.1 tidak punya ekspor berkas |

### Tingkat dukungan
Setiap impor diberi tingkat dukungan. Tingkat ini menyatakan seberapa lengkap dan teruji CyberNalar membaca format
laporan itu, bukan mutu alatnya atau kebenaran temuannya; setiap temuan tetap perlu divalidasi analis.

| Tingkat | Nama | Arti |
|---|---|---|
| L0 | Tidak dikenali | Berkas disimpan sebagai catatan impor, tetapi formatnya tidak dikenali sehingga tidak ada temuan yang dibuat; kegagalan tercatat. |
| L1 | SARIF generik | SARIF 2.1.0 dari alat yang belum punya profil. Aturan, lokasi, dan pesan terbaca; severity dari `level` SARIF, CWE hanya bila tertulis eksplisit. |
| L2 | Sebagian atau berprofil | SARIF dari alat yang punya profil (pemetaan severity, CWE, dan paket diuji), atau format asli alat yang baru diuji dengan contoh ekspor publik atau baru membaca sebagian kolom. |
| L3 | Penuh | Format asli alat; semua kolom yang dipakai CyberNalar diuji dengan laporan yang dibuat sendiri oleh alat itu terhadap aplikasi uji. |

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
| JSON Lines | Dibaca per baris; batas 16 MB per baris; nomor baris di pesan galat |
| XML | defusedxml: deklarasi entitas, referensi eksternal, dan DTD eksternal ditolak (XXE, billion laughs); DTD internal berisi deklarasi elemen saja diterima; batas 5 juta elemen |
| Arsip ZIP | Tidak didukung di MVP (cegah zip bomb) |
