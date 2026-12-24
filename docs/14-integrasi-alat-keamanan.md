# 14 — Integrasi Alat Keamanan dan Mesin Asesmen

> Status: diimplementasikan 2026-12-20 · keputusan: ADR-0019 (melanjutkan ADR-0002 "hanya impor", ADR-0003 SARIF kanonik)

CyberNalar **tidak menjalankan pemindaian**. Mesin asesmen membaca laporan yang Anda hasilkan sendiri dengan alat
pihak ketiga pada target yang Anda izinkan, lalu menormalkan, mengorelasikan, dan menyimpan hasilnya untuk
divalidasi analis. Dokumen ini mengevaluasi lima alat yang diminta, menjelaskan apa yang tersedia untuk setiap
jenis aplikasi, dan mencatat batasannya.

## 1. Evaluasi alat (diverifikasi 2026-12-20)

| Alat | Kategori | Format yang diimpor | Lisensi | Platform alat | Versi fixture |
|---|---|---|---|---|---|
| Semgrep CE / Opengrep | SAST, rahasia | JSON asli (L3), SARIF 2.1.0 (L2) | Engine LGPL-2.1; aturan registry Semgrep: Semgrep Rules License v1.0 | Linux, macOS, Windows | Semgrep 1.190.0 |
| Bandit | SAST Python | JSON asli (L3), SARIF 2.1.0 (L2, butuh `bandit[sarif]`) | Apache-2.0 | Semua platform dengan Python ≥ 3.10 (rilis 1.9.4) | 1.9.4 |
| ZAP by Checkmarx | DAST web/API | `traditional-json` (L3), `sarif-json` (L2) | Apache-2.0 | Windows, Linux (Java 17+), macOS (JRE terbundel), Docker | 2.17.1 (image dipin digest) |
| Trivy | SCA, misconfig, rahasia | JSON SchemaVersion 2 (L3), SARIF 2.1.0 (L2) | Apache-2.0 | Linux, macOS, Windows | v0.77.0, dibangun dari sumber |
| OSV-Scanner v2 | SCA | JSON (L3), SARIF 2.1.0 (L2) | Apache-2.0 | Biner SLSA3 untuk Linux, macOS, Windows | 2.8.0 |
| Gitleaks | Rahasia | JSON (L3), SARIF (L2) | MIT | Linux, macOS, Windows | v8.30.1 (`go install`) |
| Grype | SCA | JSON (L3), CycloneDX (L2), SARIF (L1) | Apache-2.0 | Linux, macOS, Windows | v0.124.0 (`go install`) |
| pip-audit | SCA Python | JSON (L3) | Apache-2.0 | Semua platform dengan Python | 2.10.1 |
| npm audit | SCA npm | JSON v2 (L3) | Artistic-2.0 (npm CLI) | Node.js | npm 10 |
| Checkov | IaC, rahasia | SARIF (L2) | Apache-2.0 | Python | 3.4.16 |
| KICS | IaC | JSON (L3), SARIF (L2) | Apache-2.0 | Linux, macOS, Windows, Docker | v2.2.3 (image) |
| Hadolint | Dockerfile | JSON (L3), SARIF (L2) | GPL-3.0-only | Linux, macOS, Windows, Docker | 2.17.0 (image) |
| CodeQL CLI | SAST | SARIF (L1) | GitHub CodeQL Terms (riset akademik, kode OSI) | Linux, macOS, Windows | bundle v2.27.7 |
| ModelScan | Model ML | JSON (L3) | Apache-2.0 | Python | 0.8.8 |
| ModelAudit | Model ML | JSON (L3), SARIF (L2) | MIT | Python | 0.3.3 |
| Nuclei | DAST | JSON Lines (L3) | MIT | Linux, macOS, Windows | v3.11.1, templates v10.5.4 |
| promptfoo | Keamanan LLM | JSON eval v3 (L3) | MIT | Node.js | 0.128.0 |
| garak | Keamanan LLM | hitlog JSON Lines (L2) | Apache-2.0 | Python | 0.18.0 |
| OWASP Dependency-Check | SCA | JSON (L3), SARIF (L1) | Apache-2.0 | Java (Linux, macOS, Windows) | 13.1.0 (kunci NVD dari secret) |
| CycloneDX | SBOM/VEX | JSON 1.4–1.7 (L2) | (format) | — | spec 1.7 dari Grype |
| Burp Suite Professional | DAST | XML isu (L2) | Komersial (PortSwigger) | Windows, macOS, Linux | contoh publik 1.6.05 dan 2020.12.1 |
| Nessus | Host/layanan | `.nessus` (L2) | Komersial (Tenable) | Windows, macOS, Linux | contoh publik (2022) |
| OpenVAS / Greenbone | Host/layanan | XML (L3) | GPL-2.0-only (openvas-scanner) | Linux (kontainer) | gvmd 26.48.0 di CI; contoh publik |

Catatan yang memengaruhi desain:

- **Semgrep**: sejak Desember 2024 sebagian field JSON/SARIF hanya terisi untuk mesin komersial yang login. Fixture
  kami membuktikannya langsung: `extra.fingerprint`, `extra.lines`, dan `fingerprints.matchBasedId/v1` berisi
  `"requires login"`. Importer memperlakukan nilai itu sebagai kosong, sehingga fingerprint CyberNalar **tidak**
  bergantung pada fingerprint Semgrep. Aturan uji ditulis sendiri (`scripts/fixtures/semgrep-rules.yml`) agar tidak
  bergantung pada Semgrep Rules License.
- **Trivy**: rilis v0.69.4 (19 Maret 2026) dan image Docker Hub v0.69.5/v0.69.6 disusupi (GHSA-69fq-xp46-6x23).
  CI fixture membangun Trivy dari sumber dengan `go install` pada tag yang dipin; isi modul diverifikasi
  `sum.golang.org`. Panduan pengguna tetap: pin versi alat dan GitHub Action ke commit.
- **OSV-Scanner**: alat ini menghubungi osv.dev saat memindai dan menulis path absolut. Karena itu impor menerima
  "akar proyek" (`path_bases`) untuk menormalkan lokasi menjadi relatif.
- **ZAP**: pemindaian *aktif* bersifat menyerang. Fixture hanya memakai spider + passive scan terhadap server uji di
  `127.0.0.1` (`scripts/fixtures/zap-plan.yaml`); CyberNalar sendiri tidak pernah menghubungi target.
- **SARIF generik (L1)**: SARIF dari alat lain (CodeQL, Checkov, KICS, ...) diterima; CWE hanya dibaca dari
  `taxa`, `relationships`, atau `tags`, tidak ditebak dari pesan.

Tingkat dukungan (support level; penjelasan untuk pengguna di docs/04 §2):

| Level | Arti |
|---|---|
| L0 | Berkas disimpan tetapi formatnya tidak dikenali; impor gagal dan tercatat. |
| L1 | SARIF 2.1.0 generik dari alat tanpa profil. |
| L2 | SARIF dari alat berprofil, atau format asli yang diuji dengan contoh publik atau dengan cakupan field sebagian (garak, CycloneDX); pemetaan severity, keyakinan, CWE, paket diuji. |
| L3 | Format asli alat; semua field yang dipakai diuji dengan laporan yang dibuat sendiri oleh alat itu (fixture nyata). |

## 2. Kemampuan per jenis aplikasi

| Jenis aset | Fungsi yang tersedia | Alat/format | Kategori temuan |
|---|---|---|---|
| Repositori kode sumber | SAST, SCA dependensi yang dideklarasikan, konfigurasi/IaC, rahasia tertanam | Semgrep, Bandit, SARIF; Trivy, OSV-Scanner | Kode (statis), Dependensi, Konfigurasi |
| Aplikasi web | Temuan dinamis dari laporan ZAP yang Anda jalankan sendiri | ZAP JSON/SARIF | Web/API (dinamis) |
| API | Temuan dinamis dari ZAP terhadap URL API berizin; SAST bila kodenya ikut diases | ZAP; Semgrep/Bandit/SARIF | Web/API (dinamis), Kode |
| Manifest dependensi | Kerentanan dependensi | Trivy, OSV-Scanner | Dependensi |
| Artefak aplikasi desktop | SCA, rahasia, dan konfigurasi pada isi artefak yang sudah diekstrak; cakupan dapat diikat ke hash artefak | Trivy, OSV-Scanner | Artefak desktop |
| Konfigurasi | Misconfig kontainer, Kubernetes, IaC | Trivy, SARIF | Konfigurasi |

Sumber kebenaran: `AssessmentCapabilityCatalog` (Domain) dan `/v1/tools` (engine).

## 3. Alur mesin asesmen

1. **Prasyarat** (`ImportService`): proyek aktif, asesmen tidak diarsipkan, aset cocok dengan domain asesmen,
   otorisasi yang mengizinkan domain itu berlaku hari ini, dan minimal satu aturan cakupan *termasuk* yang
   ditautkan ke asesmen dan berlaku untuk aset tersebut. Bila salah satu gagal, impor ditolak sebelum berkas disalin.
2. **Salin dan hash**: berkas disalin ke `files/imports/<sha256>` (baca-saja). Berkas yang sama tidak dapat diimpor
   dua kali ke asesmen yang sama (indeks unik parsial; impor yang gagal/dibatalkan boleh diulang).
3. **Job engine** `import.parse` (kontrak IPC 1.1): engine memverifikasi path di dalam workspace dan hash, memuat
   JSON dengan batas (200 MB, 500.000 hasil, kedalaman 64; NaN dan kunci ganda ditolak), mendeteksi format dari
   struktur, mem-parsing, menyamarkan rahasia, dan mengorelasikan hasil menjadi kandidat.
4. **Status dan pembatalan**: tahap `reading → validating → normalizing → correlating` dicatat di
   `assessment_sources.processing_status`; pembatalan dikirim ke engine dan dicatat sebagai `cancelled`.
   Batas waktu parsing 120 detik.
5. **Simpan** (satu transaksi): keputusan cakupan per hasil (`in_scope`, `out_of_scope_quarantined`, `excluded`),
   hasil mentah append-only, temuan baru atau penggabungan dengan temuan yang sudah ada berdasarkan fingerprint,
   bukti impor per hasil, pemetaan CWE dan CVE/GHSA/OSV, ringkasan sumber, dan entri audit berantai hash.

Fingerprint temuan = `sha256(kunci korelasi engine | id aset)`. Kunci korelasi:

| Jenis | Kunci | Aturan korelasi |
|---|---|---|
| Kode | path relatif, baris awal, CWE pertama (atau alat:aturan bila tanpa CWE) | `location_cwe` |
| Konfigurasi | path, baris (1 bila tingkat berkas), alat:aturan | `location_cwe` |
| Dependensi | manifest, nama paket ternormalisasi, versi, ID kerentanan kanonik (CVE > GHSA > lainnya) | `package_vuln` |
| Web | origin URL, alat, plugin | `alert_instance` |

Hasil verifikasi korelasi pada fixture nyata (`engines/security/tests/test_importers.py`): JSON dan SARIF dari alat
yang sama menghasilkan fingerprint identik (Bandit 12/12, Semgrep 5/5, Trivy 97/97, OSV 75/75, ZAP 11/11); Trivy dan
OSV-Scanner bertemu di 75 kerentanan yang sama; Bandit dan Semgrep bertemu di 2 temuan (SQL injection CWE-89 dan
command injection CWE-78).

## 4. Model temuan ternormalisasi

| Field yang diminta | Penyimpanan |
|---|---|
| ID temuan | `findings.id` (UUIDv7) dan `display_key` (FND-0001) |
| Judul, deskripsi | `findings.title`, `findings.description` |
| Sumber asesmen | `first_assessment_id` + provenance (`v_finding_provenance`: berkas, hash, JSON pointer, alat) |
| Aset terdampak | `findings.asset_id` |
| Lokasi sumber | `primary_location` + lokasi per hasil mentah |
| Bukti pendukung | `finding_evidence` (impor: rujukan hasil mentah; analis: catatan/lampiran ber-hash) |
| CWE | `cwe_mappings` (sumber `tool`, satu utama) |
| CVE bila ada | `cve_mappings` → `vulnerability_references` (CVE, GHSA, OSV/PYSEC) |
| Severity teknis | `findings.reported_severity` (tertinggi dari hasil); nilai asli alat di `raw_results.reported_level` |
| Keyakinan | `findings.reported_confidence` (menurut alat) |
| Status validasi | `v_finding_current_validation` dari `validation_decisions` (append-only) |
| Prioritas risiko | `risk_scores` — **belum dihitung**; prio-v1 (docs/06) direncanakan dan hanya untuk temuan terkonfirmasi |
| Status remediasi | tugas terbaru di `remediation_tasks`; UI pelacak remediasi direncanakan |
| Waktu deteksi | `first_seen_at`, `last_seen_at` |

Pemetaan severity per alat: Semgrep ERROR→tinggi, WARNING→sedang, INFO→rendah (CRITICAL/HIGH/MEDIUM/LOW apa adanya);
Bandit HIGH/MEDIUM/LOW; Trivy CRITICAL…LOW, UNKNOWN→info; OSV skor `max_severity` CVSS (≥9 kritis, ≥7 tinggi,
≥4 sedang, >0 rendah) atau `database_specific.severity` (MODERATE→sedang); ZAP riskcode 3/2/1/0 → tinggi/sedang/
rendah/info; SARIF `security-severity` bila ada, selain itu `level` (error→tinggi, warning→sedang, note→rendah).

## 5. Validasi temuan

| Status (permintaan) | Nilai | Justifikasi minimum | Aturan tambahan |
|---|---|---|---|
| Unreviewed | `not_validated` | — | keadaan awal; tidak dapat dipilih kembali |
| Under Review | `under_review` | 3 karakter | — |
| Confirmed | `confirmed` | 20 karakter | wajib merujuk bukti |
| False Positive | `false_positive` | 20 karakter | — |
| Duplicate | `duplicate` | 20 karakter | wajib temuan utama di proyek yang sama, bukan dirinya, bukan duplikat lain |
| Requires Investigation | `needs_more_evidence` | 3 karakter | — |
| Accepted Risk | `risk_accepted` | 20 karakter | wajib pemberi keputusan dan tanggal tinjau ulang di masa depan |
| (lanjutan) Tidak berlaku | `not_applicable` | 20 karakter | — |
| (lanjutan) Perbaikan terverifikasi | `fixed_verified` | 20 karakter | hanya setelah terkonfirmasi/risiko diterima; wajib bukti |

Setiap keputusan disimpan append-only (pemicu skema) dengan `supersedes_id`, bukti yang dirujuk, dan entri audit
`validation.decided` (dari → ke). Hasil alat dibedakan dari keputusan manusia: daftar temuan memiliki filter
"Hasil alat, belum diputuskan" vs "Sudah divalidasi analis" dan menampilkan asal kesimpulan di setiap baris;
keyakinan alat (`reported_confidence`) tidak pernah mengubah status validasi, demikian pula label False Positive
yang mungkin sudah ditandai di ZAP.

## 6. Batasan dan fitur yang belum ada

- **Orkestrasi pemindaian tidak tersedia** (ADR-0002). `/v1/tools` hanya memeriksa keberadaan berkas dan, atas
  permintaan, menjalankan `--version`; ZAP tidak dijalankan sama sekali.
- Belum didukung: ZAP traditional-xml, laporan red-team promptfoo, `report.jsonl` garak, Checkov JSON, PyRIT (tidak punya ekspor).
- Burp dan Nessus diuji dengan contoh publik DefectDojo, bukan pemindaian sendiri (docs/04 §1). OpenVAS juga diuji dengan pemindaian sendiri di CI.
- Fingerprint kode berbasis nomor baris: perubahan baris membuat temuan baru; analis dapat menandai temuan lama
  sebagai duplikat atau perbaikan terverifikasi.
- Pengelompokan ZAP per (origin, plugin): satu alert di banyak URL menjadi satu temuan dengan banyak instance.
- Skor prioritas risiko dan pelacak remediasi belum diimplementasikan; layar menampilkannya sebagai "belum dihitung".
- Layar impor memakai tombol "Pilih berkas"; seret-dan-lepas pada desain Figma 10 belum diimplementasikan.
- Platform: build dan uji otomatis berjalan di CI pada runner Ubuntu, Windows, dan macOS. Pengujian manual pada
  Windows dan macOS belum dilakukan.

## 7. Menghasilkan ulang fixture

`scripts/fixtures/generate.sh bandit semgrep` (lokal) dan workflow `generate-fixtures` (Trivy, OSV-Scanner, ZAP). Alat 0.2.0: `scripts/fixtures/vulnlab.sh` dan workflow `generate-fixtures-vulnlab` terhadap `tests/sample-apps/vulnlab-portal` (berkas repo dan portal di 127.0.0.1 runner; input `only` memilih alat), `generate-fixture-dependency-check`, dan percobaan `generate-fixture-openvas`. Fixture contoh publik (Burp, Nessus, OpenVAS) mencatat URL asal dan sha256 di manifest.
Setiap folder fixture memiliki `manifest.json` berisi versi alat, perintah, dan SHA-256; uji menolak fixture yang
berubah tanpa manifest. Keluaran engine yang direkam untuk uji .NET dijaga oleh `test_recorded_results.py`.

## Sumber

- Semgrep CE: [Important updates to Semgrep OSS](https://semgrep.dev/blog/2024/important-updates-to-semgrep-oss), [FAQ lisensi](https://semgrep.dev/docs/faq/overview), [Semgrep JSON and SARIF fields](https://semgrep.dev/docs/semgrep-appsec-platform/json-and-sarif), [Opengrep vs Semgrep](https://semgrep.dev/docs/faq/comparisons/opengrep)
- Bandit: [PyPI bandit 1.9.4](https://pypi.org/pypi/bandit/), [Arch Linux bandit 1.9.4 (Apache-2.0)](https://archlinux.org/packages/extra/any/bandit/)
- ZAP: [Getting Started](https://www.zaproxy.org/getting-started/), [ZAP 2.17.0](https://www.zaproxy.org/blog/2025-12-15-zap-2-17-0/)
- Trivy: [Reporting formats](https://trivy.dev/docs/v0.67/configuration/reporting/), [GHSA-69fq-xp46-6x23](https://osv.dev/vulnerability/GHSA-69fq-xp46-6x23)
- OSV-Scanner: [Installation](https://google.github.io/osv-scanner/installation), [README](https://github.com/google/osv-scanner), [Announcing OSV-Scanner V2](https://blog.google/security/announcing-osv-scanner-v2-vulnerability/)
