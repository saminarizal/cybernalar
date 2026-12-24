# 18. Rencana importer 0.2.0: verifikasi format laporan

Status: **rencana, belum diimplementasi.** Dokumen ini mencatat hasil pemeriksaan format laporan resmi setiap alat yang diminta untuk 0.2.0 (diperiksa 2026-12-24 dari dokumentasi resmi atau kode sumber alat). Importer baru hanya dibuat untuk format yang terdokumentasi dan diuji dengan berkas hasil nyata dari alat tersebut (prinsip ADR-0019: tidak ada fixture karangan).

CyberNalar tetap hanya **mengimpor** hasil. Semua alat di bawah dijalankan pengguna sendiri, pada target dan lingkungan yang diizinkan.

## Ringkasan keputusan

| Kategori | Alat | Format yang akan didukung | Sumber verifikasi | Keputusan |
|---|---|---|---|---|
| Rahasia | Gitleaks | JSON asli (bawaan), SARIF | README Gitleaks: `-f, --report-format` (json, csv, junit, sarif) | Didukung. Laporan Gitleaks memuat nilai rahasia; importer menyamarkannya, dan panduan menyarankan `--redact`. |
| SCA | Grype | JSON asli, SARIF, CycloneDX | Referensi CLI Grype: `-o json, table, cyclonedx, cyclonedx-json, sarif, template` | Didukung (JSON asli dan SARIF). |
| SCA | pip-audit | JSON, CycloneDX JSON | README pip-audit: `--format` (columns, json, cyclonedx-json, cyclonedx-xml, markdown) | Didukung (JSON). |
| SCA | npm audit | `npm audit --json`, `auditReportVersion: 2` | Dokumentasi npm audit; npm-audit-report (format v2 sejak npm 7) | Didukung untuk v2 saja. Format v1 (npm 6 ke bawah) tidak didukung. |
| SCA | OWASP Dependency-Check | JSON, SARIF (juga XML) | Argumen CLI Dependency-Check: HTML, XML, CSV, JSON, JUNIT, SARIF, JENKINS, GITLAB | Didukung (JSON dan SARIF). |
| IaC | Checkov | SARIF, JSON | checkov.io, Outputs: SARIF (`-o sarif`), CycloneDX, CSV, JUnit | Didukung (SARIF dulu). |
| IaC | KICS | JSON, SARIF | docs.kics.io, Results: cyclonedx, glsast, html, json, junit, pdf, sarif, sonarqube | Didukung (JSON dan SARIF). |
| Container | Hadolint | JSON, SARIF | Man page Hadolint: `-f` (tty, json, checkstyle, ..., sarif) | Didukung (JSON). |
| SAST | CodeQL | SARIF (`sarifv2.1.0`) | Dokumentasi GitHub "About SARIF output" | Didukung. **Lisensi:** CodeQL CLI hanya boleh dipakai untuk riset akademik dan untuk kode berlisensi open source (OSI); kode privat memerlukan lisensi GitHub Code Security/Advanced Security. |
| DAST | Nuclei | JSONL (`-jsonl-export`), JSON (`-json-export`), SARIF (`-sarif-export`) | README/opsi CLI Nuclei | Didukung (JSONL). Pasangan request/response mentah dapat memuat rahasia; panduan menyarankan `-omit-raw` atau `-redact`. |
| DAST | Burp Suite | XML "Export issue data" (Professional/Enterprise) | Dokumentasi PortSwigger, Report settings | Bergantung pada contoh nyata. Burp Community tidak memiliki pemindai dan ekspor laporan. Strukturnya ditentukan DTD internal di dalam berkas, jadi importer hanya dibuat setelah ada berkas ekspor asli dari pengguna. |
| Infrastruktur | Nessus | `.nessus` (NessusClientData_v2, XML) | developer.tenable.com, Export File Formats; docs.tenable.com, Scan Exports | Bergantung pada contoh nyata dari Nessus (misalnya Nessus Essentials). |
| Infrastruktur | OpenVAS / Greenbone | Laporan XML GMP (`get_reports`, format XML bawaan) | Dokumentasi gvm-tools (scripting) | Bergantung pada contoh nyata (Greenbone Community Edition). |
| Format umum | CycloneDX SBOM/VEX | JSON 1.4 sampai 1.6, `vulnerabilities[].analysis.state` | Spesifikasi CycloneDX (Ecma-424), use case VEX | Didukung. Status VEX (misalnya `not_affected`) disimpan sebagai **pernyataan pemasok/alat**, tidak mengubah status validasi analis. |
| AI/LLM | garak | `*.hitlog.jsonl` (dan `report.jsonl`) | reference.garak.ai, Reporting | Didukung dengan versi garak yang dipin. Dokumentasi garak menyatakan format laporan dapat berubah pada kenaikan versi minor. |
| AI/LLM | promptfoo | `results.json` (`version: 3`) dari `eval -o` atau `redteam eval -o` | promptfoo.dev, Output Formats | Didukung untuk skema versi 3. |
| AI/LLM | PyRIT | Tidak ada berkas ekspor di PyRIT 1.2.1 | Diperiksa langsung di CI (run generate-fixtures-vulnlab 51423273123): `MemoryInterface` PyRIT 1.2.1 tidak punya method ekspor apa pun, termasuk `export_conversations` yang dicatat sebelumnya. | **Tidak didukung di 0.2.0.** Rencana awal mengandalkan ekspor memori JSON; API itu tidak ada di versi yang diuji. Memori PyRIT hanya tersimpan di basis data SQLite/Azure SQL internalnya, yang skemanya bukan format laporan dan tidak dijadikan format impor. |
| AI/ML | ModelScan | JSON (`-r json -o berkas.json`) | README ModelScan | Didukung. |
| AI/ML | ModelAudit (pengganti picklescan) | JSON, SARIF (`--format json/sarif`) | Pengumuman open-source ModelAudit (promptfoo) dan dokumentasi `promptfoo scan-model` | Didukung. picklescan diganti karena hanya menghasilkan keluaran teks dan kode keluar, tanpa format yang dapat dibaca mesin (README picklescan). |

Jumlah: 17 alat direncanakan untuk 0.2.0, semuanya dengan format laporan terdokumentasi. 14 dapat langsung dibuat dengan berkas uji dari CI; 3 (Burp, Nessus, OpenVAS) dibuat setelah tersedia berkas ekspor asli karena memerlukan lisensi atau server sendiri. Bersama 5 alat yang sudah didukung di 0.1.0, totalnya 22 alat. PyRIT dikeluarkan karena tidak memiliki format ekspor (lihat tabel). SARIF generik dan CycloneDX SBOM/VEX dihitung terpisah sebagai format umum.

## Sumber berkas uji

- **Dapat dibuat di CI** terhadap aplikasi contoh `tests/sample-apps/vulnlab-portal` (dalam runner, tanpa target luar): Gitleaks, Grype, pip-audit, npm audit, Dependency-Check, Checkov, KICS, Hadolint, CodeQL (riset akademik), ModelScan (berkas model contoh), promptfoo (penyedia OpenAI-kompatibel ke asisten portal lokal), garak (generator OpenAICompatible ke portal lokal), ModelAudit (berkas model contoh), Nuclei (terhadap layanan lokal di runner).
- **Perlu berkas dari pengguna** karena lisensi atau infrastruktur: Burp Suite Professional, Nessus, OpenVAS.

## Urutan kerja

1. Sesuaikan batas impor (ukuran, kedalaman, JSONL baris demi baris, XML tanpa entitas eksternal) untuk format baru.
2. Importer per alat, masing-masing dengan berkas nyata, tes, dan catatan versi alat yang diuji.
3. Katalog alat (`app/tools/catalog.py`) dan layar Import diperbarui.
4. Dokumentasi `docs/04-importer-dan-format.md` dan `docs/14-integrasi-alat-keamanan.md` diperbarui.


## Status implementasi (diperbarui 24 Desember 2026)

Fixture nyata dibuat oleh `.github/workflows/generate-fixtures-vulnlab.yml` terhadap `tests/sample-apps/vulnlab-portal`
(berkas di repo dan portal di 127.0.0.1 dalam runner). Versi alat dan perintah tercatat di `manifest.json` tiap fixture.

| Alat | Fixture | Importer | Catatan |
|---|---|---|---|
| Gitleaks v8.30.1 | JSON, SARIF | `gitleaks-json` (L3); SARIF lewat importer SARIF generik | Rahasia selalu disamarkan, juga tanpa `--redact`. |
| Grype v0.124.0 | JSON, SARIF | `grype-json` (L3) | Severity asli disimpan; KEV, EPSS, CVSS tetap di data mentah. |
| pip-audit 2.10.1 | JSON | `pip-audit-json` (L3) | |
| npm audit (npm 10) | JSON v2 | `npm-audit-json` (L3) | Versi terpasang tidak dilaporkan npm audit. |
| Checkov 3.4.16 | SARIF, JSON | SARIF generik, profil `configuration` | JSON tidak didukung: severity null di versi open source, path absolut runner. |
| KICS v2.2.3 | JSON, SARIF | `kics-json` (L3); SARIF generik | JSON membawa CRITICAL dan CWE. |
| Hadolint 2.17.0 | JSON, SARIF | `hadolint-json` (L3); SARIF generik | Laporan dari stdin tidak memuat nama Dockerfile (diberi peringatan). |
| ModelScan 0.8.8 | JSON | `modelscan-json` (L3) | CWE-502 untuk pemindai operator tidak aman. |
| ModelAudit 0.3.3 | JSON, SARIF | `modelaudit-json` (L3); SARIF generik | |
| Nuclei v3.11.1 (templates v10.5.4) | JSONL | `nuclei-jsonl` (L3) | `rule_id` = template:matcher; header otorisasi/cookie di `curl-command`, `request`, `response` disamarkan. |
| promptfoo 0.128.0 | JSON (results v3) | `promptfoo-json` (L3) | Uji gagal = temuan, uji lulus = status `pass`. Nilai yang dijaga asersi `not-contains` disamarkan bila tidak ada di masukan uji. Tanpa severity/CWE dari alat. |
| garak 0.18.0 | hitlog JSONL | `garak-hitlog` (L2) | Probe `latentinjection.LatentInjectionFactSnippetEiffel` ke asisten portal: 207 gagal dari 256 (sama dengan entri `eval`). Hit berkorelasi ke satu temuan per probe+detektor. `report.jsonl` (3,6 MB) tidak disimpan dan tidak diimpor. garak dipasang di lingkungan sendiri (tidak dapat bersama PyRIT). |
| CodeQL 2.27.7 (bundle dipin) | SARIF | SARIF generik (L1) | Suite `python-security-extended` pada `app/` portal: 9 hasil (path injection, open redirect, SSRF, ...), CWE dari tag. Dipakai di bawah ketentuan riset akademik dan kode open source. |
| CycloneDX 1.4–1.7 | SBOM+kerentanan dari Grype (`-o cyclonedx-json`, spec 1.7) | `cyclonedx-json` (L2) | 42 hasil, sama dengan JSON Grype. Pernyataan VEX (`analysis`) dicatat sebagai pernyataan dokumen, tidak mengubah validasi analis; diuji dengan dokumen VEX sintetis berlabel karena belum ada alat di CI yang menulis VEX. |
| Dependency-Check 13.1.0 | JSON, SARIF | `dependency-check-json` (L3); SARIF generik | Tanpa kunci API, NVD membalas 429 (run 51480607335). Dengan secret `NVD_API_KEY` milik pemilik repo: 16 dependensi dianalisis, 4 rentan, 10 kerentanan (2 critical, 4 high, 4 medium). Lebih sedikit dari pip-audit karena pencocokan CPE dan analyzer Python eksperimental; dicatat apa adanya. |
| Burp Suite (1.6.05, 2020.12.1) | contoh publik XML | `burp-xml` (L2) | Contoh ekspor dari suite uji DefectDojo (BSD-3-Clause, `LICENSE-DefectDojo.md`), bukan pemindaian CyberNalar: pemindai Burp hanya di edisi Professional. Request/response base64 didekode; header cookie/otorisasi disamarkan. |
| Nessus | contoh publik `.nessus` | `nessus-xml` (L2) | Contoh DefectDojo (pemindaian testphp.vulnweb.com, 2022). Nessus Essentials butuh kode aktivasi akun Tenable, jadi tidak dijalankan di CI. Lokasi `proto://host:port`, severity 0–4 apa adanya. |
| OpenVAS / Greenbone | contoh publik XML | `openvas-xml` (L2) | Contoh DefectDojo; alamat host di contoh sudah disamarkan oleh DefectDojo (mis. `192.168.1.1001`, bukan IPv4 sah), jadi berkas ini data uji yang disunting. Pemindaian OpenVAS sungguhan di CI (run 51473930814, gvmd 26.48.0, feed 199.202 NVT, Full and fast) terhadap kontainer vulnlab-portal: 6 temuan tingkat host (5 Log, 1 Low: ICMP timestamp, CVE-1999-0524), fixture `openvas-ci`. Tidak ada temuan di port 5000 karena portal tidak berjalan: folder aplikasi dipasang baca-saja dan `portal.py` gagal membuka `portal.db` (`sqlite3.OperationalError`, terlihat di run 51482618433 yang memakai mount yang sama). Jadi fixture ini hanya menguji importer pada temuan tingkat host, bukan hasil pemindaian aplikasi web. Workflow kini menyalin aplikasi ke folder yang bisa ditulis dan memeriksa port 5000 sebelum memindai. |

**Snippet konfigurasi disamarkan.** Checkov menaruh seluruh manifest Kubernetes, termasuk nilai env `ADMIN_API_KEY`,
di snippet setiap hasil. Untuk semua temuan `configuration` (SARIF, KICS, Hadolint), nilai kunci sensitif (password,
secret, token, api_key, private_key, access_key, credential) dan pasangan env Kubernetes `name`/`value` disamarkan
sebelum disimpan; rujukan seperti `var.x`, `${...}`, `{{ ... }}` tidak diubah.

**Kontrak dan basis data.** Kontrak IPC 1.3 (aditif) menambah format baru dan kategori alat `ai_ml`. Migrasi
`0005_import_formats_0_2` memperluas CHECK `assessment_sources.detected_format`; migrasi ini dibuat oleh `scripts/db/gen_0005_import_formats.py` dan dibuat ulang setiap format bertambah sampai 0.2.0 dirilis. Satu katalog format di .NET
(`CyberNalar.Domain.Imports.ImportFormats`) dipakai validasi impor, label, dan layar Import; tes memastikan katalog,
skema kontrak, CHECK basis data, dan registri engine sama.

**Contoh publik.** Fixture Burp, Nessus, dan OpenVAS berasal dari `unittests/scans` DefectDojo (commit
`83ed1197`), tercatat di `manifest.json` masing-masing dengan URL asal dan sha256. Contoh ini menguji format, bukan
kemampuan deteksi, dan tidak dibandingkan dengan fixture vulnlab-portal. Status naik bila tersedia ekspor dari
pemindaian sendiri pada target yang berwenang.

**Kebijakan severity untuk alat tanpa severity** (Gitleaks, pip-audit): field severity asli dibiarkan kosong dan hasil
diberi `medium`, setara level bawaan SARIF (`warning`). Prioritas akhir tetap dari analis dan TOPSIS; severity dari alat
lain yang melaporkan kerentanan yang sama tetap terlihat lewat korelasi.

**Batas impor baru:** JSON Lines dibaca per baris (batas ukuran per baris, nomor baris di pesan galat); XML diparse
dengan defusedxml, deklarasi entitas, referensi eksternal, dan DTD eksternal ditolak, DTD internal berisi deklarasi
elemen saja (ekspor Burp) diterima.
