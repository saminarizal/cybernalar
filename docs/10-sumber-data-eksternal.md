# 10 — Sumber Data Intel Eksternal

> Status: Draft Phase 0 · diverifikasi 2026-12-19 · semua dipakai sebagai **snapshot luring** (ADR-0005)

## 1. Ringkasan kelayakan
| Sumber | Akses | Lisensi | Status | Catatan |
|---|---|---|---|---|
| CISA KEV | JSON publik tanpa kunci; mirror `cisagov/kev-data` di GitHub | CC0 1.0 | GO | Diperbarui saat katalog berubah |
| FIRST EPSS | Berkas skor harian (CSV) + API `api.first.org/data/v1/epss` | Syarat penggunaan FIRST ❓ (cek Phase 1) | GO | Model v5 (`v2026.06.15`) menurut halaman data FIRST, menggantikan v4 (Maret 2025) — verifikasi langsung di Phase 1 ❓ |
| MITRE CWE | Unduhan XML/CSV | Syarat penggunaan MITRE ❓ | GO | Untuk nama dan deskripsi CWE |
| OSV.dev | Ekspor massal per ekosistem | Bervariasi per sumber ❓ | GO-KONDISIONAL | Untuk temuan SCA |
| NVD API 2.0 | API (kunci opsional) | Domain publik | TERBATAS | Lihat §3 |
| CVE.org (CVE List) | Repo `CVEProject/cvelistV5` | — ❓ | GO | Skor CVSS dari CNA bila ada |

## 2. Program CVE
April 2025 kontrak CISA–MITRE hampir berakhir dan diperpanjang 11 bulan; CVE Foundation dibentuk. Per laporan awal 2026, kontrak dinegosiasi ulang tanpa tenggat dekat dan program dinyatakan didanai penuh, walau ketentuannya tidak dipublikasikan. **Implikasi:** CyberNalar tidak bergantung pada satu sumber; ID CVE disimpan apa adanya dan enrichment dapat diganti.

## 3. NVD sejak 15 April 2026
NIST beralih ke enrichment berbasis risiko: CVE dengan tanggal terbit NVD sebelum 1 Maret 2026 yang belum diperkaya (±29.000) dipindah ke status "Not Scheduled"; NIST juga berhenti rutin menambahkan skor severity sendiri dan memakai skor dari CNA. **Implikasi:** CyberNalar tidak boleh mengandalkan CVSS/CPE dari NVD; komponen keparahan memakai CVSS dari CNA bila ada, dan menampilkan "tidak tersedia" bila tidak ada (tidak ditebak).

## 4. Pembaruan
- Pengguna memilih "Perbarui data intel" → unduh berkas lengkap → verifikasi → simpan dengan tanggal.
- Installer menyertakan snapshot awal bertanggal; UI selalu menampilkan umur data.

## 5. Sumber basis pengetahuan RAG (diverifikasi 2026-12-20)
| Sumber | Lisensi | Akses | Catatan |
|---|---|---|---|
| MITRE CWE | CWE Terms of Use (salinan wajib memuat penanda hak cipta MITRE) | zip XML resmi `cwe.mitre.org/data/xml/cwec_latest.xml.zip` | Nama lisensi beserta kewajibannya ikut tersimpan pada setiap rujukan |
| OWASP Cheat Sheet Series | CC BY-SA 4.0 | repositori `OWASP/CheatSheetSeries` (commit dicatat) | Atribusi dan URI halaman per rujukan |
| OWASP Top 10:2025 | CC BY-SA 4.0 | repositori `OWASP/Top10` (commit dicatat) | — |
| NIST SP 800-218 (SSDF 1.1) | Karya pegawai pemerintah AS, tidak dilindungi hak cipta di AS (17 U.S.C. §105); dapat dilindungi di negara lain | PDF resmi `nvlpubs.nist.gov` | — |
| CVE Records (CVE JSON 5) | CVE Terms of Use | per-ID dari `CVEProject/cvelistV5` atau berkas | Tidak diunduh massal |
| GitHub Advisory Database (format OSV) | CC BY 4.0 | per-ID via OSV atau berkas | — |
| Dokumen pengguna | diisi pengguna (wajib) | berkas lokal | Pengguna bertanggung jawab atas haknya |

Sumber tanpa lisensi yang jelas tidak dimasukkan ke registri. CISA KEV dan FIRST EPSS (§1) belum dimuat sebagai snapshot.

## 6. Referensi
- CISA KEV: https://www.cisa.gov/known-exploited-vulnerabilities-catalog · https://github.com/cisagov/kev-data
- FIRST EPSS: https://www.first.org/epss/ · https://api.first.org/epss
- EPSS v5: https://research.empiricalsecurity.com/research/epss-v5-is-here
- NVD April 2026: https://www.nist.gov/news-events/news/2026/04/nist-updates-nvd-operations-address-record-cve-growth
- Kontrak CVE: https://www.csoonline.com/article/4142600/ · https://therecord.media/cisa-extends-cve-program-contract-with-mitre
- Insiden Trivy: https://github.com/aquasecurity/trivy/security/advisories/GHSA-69fq-xp46-6x23
- Lisensi Semgrep: https://semgrep.dev/docs/faq/comparisons/opengrep
- ZAP report templates: https://zaproxy.org/docs/desktop/addons/report-generation/templates
- OWASP Benchmark: https://owasp.org/www-project-benchmark/
- .NET MAUI support policy: https://dotnet.microsoft.com/en-us/platform/support/policy/maui
