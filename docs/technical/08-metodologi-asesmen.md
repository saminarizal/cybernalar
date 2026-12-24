# 08 — Security Assessment Methodology

> Berlaku untuk CyberNalar 0.2.0 · Dasar keputusan: ADR-0002, ADR-0004, ADR-0019, ADR-0021, ADR-0022, ADR-0024

## 1. Posisi metodologi
CyberNalar mendukung asesmen keamanan aplikasi **berbasis impor**. Pengujian dilakukan oleh alat yang dipilih dan dijalankan analis. CyberNalar mengelola bukti, analisis, keputusan, prioritas, remediasi, dan pelaporan, tetapi tidak memindai, mengeksploitasi, atau menghubungi target.

Tahapannya selaras secara garis besar dengan pembagian perencanaan, pelaksanaan, dan pasca-pelaksanaan pada NIST SP 800-115. Keselarasan ini bukan klaim kepatuhan terhadap standar mana pun.

## 2. Prasyarat etis dan legal
1. **Otorisasi tertulis dari pemilik aset** sebelum alat dijalankan. Di CyberNalar, otorisasi dicatat per proyek: pemberi izin, masa berlaku, jenis asesmen yang diizinkan, dan dokumen izin opsional dengan hash SHA-256. Analis juga wajib menyatakan bahwa izin itu sah.
2. **Lingkungan terkendali.** Pemindaian aktif (DAST, infrastruktur) dijalankan terhadap lingkungan uji atau dengan persetujuan pemilik. Hindari pengujian destruktif, serangan kredensial, dan otomasi eksploitasi.
3. **Data sensitif.** Hasil asesmen tetap di workspace lokal. Model jarak jauh hanya dipakai dengan persetujuan per proyek dan profil redaksi yang sesuai.

## 3. Tahapan
| No | Tahap | Kegiatan | Di CyberNalar | Keluaran |
|---|---|---|---|---|
| 1 | Perencanaan | Tujuan, pemilik aset, otorisasi, aset, cakupan | Proyek, otorisasi, aset (6 jenis), aturan Include/Exclude | Proyek dengan otorisasi aktif |
| 2 | Asesmen | Menentukan domain dan aturan cakupan yang berlaku | Asesmen (SAST, DAST, SCA, artefak desktop, konfigurasi) | Asesmen draf |
| 3 | Pengumpulan bukti | Menjalankan alat dan mengekspor laporan | Di luar aplikasi; layar Import menampilkan cara ekspor per alat | Berkas laporan alat |
| 4 | Impor dan normalisasi | Memasukkan laporan, menyamakan model temuan, menggabungkan duplikat | Import tool results (22 format) | Temuan dengan provenance; karantina di luar cakupan |
| 5 | Triase | Memilah temuan; opsional meminta hipotesis AI | AI Analyst, Knowledge Base | Hipotesis berbasis bukti (bukan keputusan) |
| 6 | Validasi | Memutuskan status setiap temuan dengan alasan dan bukti | Finding detail, Validation review | Keputusan manusia yang tercatat |
| 7 | Prioritas | Mengurutkan temuan terkonfirmasi | Calculate ranking (TOPSIS) | Peringkat dengan penjelasan dan sensitivitas |
| 8 | Remediasi | Merencanakan dan melacak perbaikan | Remediation board dan item | Item dengan status dan riwayat |
| 9 | Verifikasi perbaikan | Asesmen ulang atau bukti perbaikan, lalu persetujuan analis | Asesmen verifikasi, verifikasi item | Status Resolved atau Reopened |
| 10 | Pelaporan | Menyusun laporan dari isi beku | Report builder, preview, ekspor | Laporan berversi dengan hash |
| 11 | Penutupan | Arsip proyek, cadangan | Archive project, Create backup | Proyek terarsip; jejak audit utuh |

## 4. Alat dan format yang didukung
| Domain | Alat (format) | Tingkat |
|---|---|---|
| SAST | Semgrep/Opengrep (JSON, SARIF), Bandit (JSON, SARIF), CodeQL (SARIF), SARIF generik | L3; SARIF L1/L2 |
| Rahasia | Gitleaks (JSON, SARIF) | L3 |
| SCA | Trivy, OSV-Scanner, Grype, pip-audit, npm audit v2, OWASP Dependency-Check (JSON); CycloneDX 1.4–1.7 SBOM/VDR/VEX | L3; CycloneDX L2 |
| Konfigurasi dan IaC | Trivy (misconfig), KICS, Hadolint, Checkov (SARIF) | L3; SARIF L2 |
| DAST | ZAP (traditional-json), Nuclei (JSON Lines), Burp Suite (XML) | L3; Burp L2 |
| Infrastruktur | OpenVAS (XML), Nessus (`.nessus`) | OpenVAS L3; Nessus L2 |
| Model ML dan aplikasi LLM | ModelScan, ModelAudit (JSON), promptfoo (JSON), garak (hitlog) | L3; garak L2 |

Arti tingkat L0–L3 ada di [docs/04](../04-importer-dan-format.md) §2. Daftar ini diperiksa otomatis oleh `scripts/sync_formats.py --check`.

## 5. Normalisasi
- **Keparahan.** Keparahan asli alat tetap disimpan di samping keparahan hasil pemetaan (Critical, High, Medium, Low, Info). Keparahan bukan skor prioritas.
- **CWE.** CWE diambil dari laporan bila tersedia. Usulan CWE dari AI hanya alat bantu pemetaan.
- **Sidik jari.** Duplikat dikenali dengan aturan per jenis temuan, misalnya lokasi kode, paket dan kerentanan, atau alert dan instance. Duplikat digabung dan semua hasil mentah tetap tertaut.
- **Cakupan.** Hasil di luar aturan cakupan atau di luar masa otorisasi dikarantina sebagai hasil mentah dan tidak menjadi temuan.

## 6. Validasi
| Status | Arti | Syarat |
|---|---|---|
| Not reviewed | Belum ada keputusan | Status awal; tidak dapat dikembalikan ke sini |
| Under review | Sedang ditinjau | Alasan minimal 3 karakter |
| Needs investigation | Bukti belum cukup | Alasan minimal 3 karakter |
| Confirmed | Kerentanan nyata pada aset ini | Alasan minimal 20 karakter dan bukti tersimpan yang integritasnya baik |
| False positive | Bukan kerentanan | Alasan minimal 20 karakter |
| Duplicate | Sama dengan temuan lain di proyek yang sama | Alasan minimal 20 karakter |
| Not applicable | Tidak berlaku untuk konteks aset | Alasan minimal 20 karakter |
| Accepted risk | Risiko diterima pemilik | Alasan minimal 20 karakter |
| Fix verified | Perbaikan terbukti | Hanya dari Confirmed atau Accepted risk; bukti wajib; bila ada item remediasi terbuka, hanya lewat verifikasi item itu |

Hipotesis AI (`likely_true_positive`, `likely_false_positive`, `insufficient_evidence`) tidak pernah menjadi status validasi.

## 7. Prioritas
Prioritas dihitung hanya untuk temuan terkonfirmasi, dengan TOPSIS atas empat kriteria yang tidak saling tumpang tindih:

| Kriteria | Sumber |
|---|---|
| Keparahan teknis | CVSS dari CNA bila ada; selain itu keparahan alat dipetakan ke titik tengah pita CVSS v3.x |
| Bukti eksploitasi | CISA KEV (nilai 1) bila tercantum; selain itu probabilitas EPSS. **Belum tersedia di 0.2.0:** snapshot KEV dan EPSS belum dimuat, sehingga kriteria ini selalu dihitung sebagai data hilang |
| Kekritisan aset | Nilai 1–5 yang diisi analis |
| Keyakinan bukti | Keputusan manusia bila ada; selain itu gabungan keyakinan alat, korelasi lintas alat, dan hipotesis AI bila dipilih |

Semua kriteria berarah benefit. Bobot sama atau entropi. prio-v1 adalah baseline. Analisis sensitivitas (Kendall tau, rank reversal) menunjukkan stabilitas peringkat. Batas yang diketahui: manfaat kriteria kontekstual belum teruji pada data nyata (AUD-06).

## 8. Remediasi dan verifikasi
Enam status: Open, Reopened, In progress, Pending verification, Resolved, Accepted risk. Item hanya dapat dibuat untuk temuan terkonfirmasi. Resolved mensyaratkan bukti verifikasi per temuan dan persetujuan analis, dan bukti yang integritasnya gagal tidak diterima. Penolakan verifikasi mengembalikan item ke In progress. Pembukaan kembali mengembalikan temuan ke Confirmed.

## 9. Pelaporan
Laporan selalu memuat sampul, pengungkapan analisis AI, dan batasan asesmen. Temuan terverifikasi, belum diverifikasi, dan hipotesis AI berada di bagian terpisah dan berlabel. Isi dibekukan dengan hash sebelum diekspor. Rahasia dan path lokal disamarkan, dan lampiran tidak disalin ke laporan.

## 10. Batasan metodologi
- Kualitas asesmen bergantung pada alat yang dijalankan dan konfigurasinya. CyberNalar tidak menutup celah cakupan alat.
- Pemeriksaan manual oleh penguji, misalnya logika bisnis dan otorisasi, dapat dicatat sebagai bukti catatan analis. CyberNalar tidak mengotomasinya.
- Hipotesis AI terbukti bisa salah (AUD-05). Hipotesis hanya untuk membantu urutan peninjauan.
