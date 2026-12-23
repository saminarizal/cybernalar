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
| AI/LLM | PyRIT | Ekspor JSON dari memori PyRIT (`export_conversations(..., export_type="json")`), berisi percakapan dan skor | Dokumentasi PyRIT, Exporting data; parser DefectDojo untuk ekspor JSON PyRIT | Didukung lewat berkas ekspor itu. PyRIT tidak menulis laporan sendiri, jadi pengguna menjalankan satu langkah ekspor; skema diuji dengan ekspor nyata dari versi PyRIT yang dipin. |
| AI/ML | ModelScan | JSON (`-r json -o berkas.json`) | README ModelScan | Didukung. |
| AI/ML | ModelAudit (pengganti picklescan) | JSON, SARIF (`--format json/sarif`) | Pengumuman open-source ModelAudit (promptfoo) dan dokumentasi `promptfoo scan-model` | Didukung. picklescan diganti karena hanya menghasilkan keluaran teks dan kode keluar, tanpa format yang dapat dibaca mesin (README picklescan). |

Jumlah: 18 alat direncanakan untuk 0.2.0, semuanya dengan format laporan terdokumentasi. 15 dapat langsung dibuat dengan berkas uji dari CI; 3 (Burp, Nessus, OpenVAS) dibuat setelah tersedia berkas ekspor asli karena memerlukan lisensi atau server sendiri. Bersama 5 alat yang sudah didukung di 0.1.0, totalnya 23 alat. SARIF generik dan CycloneDX SBOM/VEX dihitung terpisah sebagai format umum.

## Sumber berkas uji

- **Dapat dibuat di CI** terhadap aplikasi contoh di `tests/sample-apps` (dalam runner, tanpa target luar): Gitleaks, Grype, pip-audit, npm audit, Dependency-Check, Checkov, KICS, Hadolint, CodeQL (riset akademik), ModelScan (berkas model contoh), promptfoo (penyedia `echo`), garak (generator uji bawaan), PyRIT (target uji lokal, lalu ekspor memori), ModelAudit (berkas model contoh), Nuclei (terhadap layanan lokal di runner).
- **Perlu berkas dari pengguna** karena lisensi atau infrastruktur: Burp Suite Professional, Nessus, OpenVAS.

## Urutan kerja

1. Sesuaikan batas impor (ukuran, kedalaman, JSONL baris demi baris, XML tanpa entitas eksternal) untuk format baru.
2. Importer per alat, masing-masing dengan berkas nyata, tes, dan catatan versi alat yang diuji.
3. Katalog alat (`app/tools/catalog.py`) dan layar Import diperbarui.
4. Dokumentasi `docs/04-importer-dan-format.md` dan `docs/14-integrasi-alat-keamanan.md` diperbarui.
