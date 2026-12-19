# 01 — Visi Produk dan Ruang Lingkup

> Status: Draft Phase 0 · 2026-12-19 · Pemilik: Samin Arizal

## 1. Identitas produk
| Atribut | Nilai |
|---|---|
| Nama | **CyberNalar** |
| Tagline | *Keamanan Siber yang Bernalar* |
| Jenis | AI-Assisted Application Security Assessment |
| Platform | Desktop Windows (x64) dan macOS (Apple Silicon) |
| Arah desain | Modern Enterprise Security 2027 |
| Arsitektur | Modular, local-first, privacy-first |
| Konteks riset | Aplikasi pendukung tesis **XAI-VD** (Magister Teknologi Informasi, UBSI) |
| Keluarga produk | Saudara dari **CiteNalar** (stack, pola rilis, dan konvensi UI yang sama) |

## 2. Pernyataan masalah
Analis keamanan dan pengembang menerima keluaran dari banyak alat (SAST, SCA, secret scanning, DAST) dalam format yang berbeda-beda. Keluaran ini:
1. **Bising**: sebagian besar temuan SAST adalah false positive, dan triase manualnya mahal (lihat 09 §2).
2. **Terpecah**: temuan yang sama dilaporkan oleh beberapa alat tanpa korelasi.
3. **Miskin konteks risiko**: severity alat tidak mencerminkan eksploitasi nyata (KEV/EPSS) maupun konteks aset.
4. **Tidak dapat dijelaskan**: bila AI dipakai untuk triase, alasan keputusannya biasanya tidak tampak bagi analis.

## 3. Visi
CyberNalar membantu analis **bernalar atas bukti**: mengimpor hasil pemindaian yang sah, mengorelasikan bukti, mengajukan **hipotesis AI yang dapat dijelaskan** (SHAP/LIME dari model XAI-VD), lalu menyerahkan keputusan akhir kepada manusia. Laporan akhirnya memisahkan dengan tegas antara **temuan terverifikasi manusia** dan **hipotesis AI**.

## 4. Persona
| Persona | Kebutuhan utama |
|---|---|
| Analis keamanan aplikasi | Triase cepat, bukti lengkap, laporan siap kirim |
| Pengembang | Tahu temuan mana yang nyata dan cara memperbaikinya |
| Peneliti (Anda) | Eksperimen yang dapat direproduksi, ekspor dataset dan metrik |
| Dosen pembimbing / penguji | Melihat jejak keputusan (audit) dan penjelasan model |

## 5. Prinsip inti → konsekuensi desain
| # | Prinsip | Konsekuensi konkret |
|---|---|---|
| 1 | Analisis berbasis bukti | Setiap temuan menyimpan *provenance*: file impor, hash SHA-256, alat, versi, waktu impor |
| 2 | Validasi AI dengan manusia | Status "Terkonfirmasi" hanya dapat diberikan manusia (ADR-0004) |
| 3 | Rekomendasi AI yang dapat dijelaskan | Setiap hipotesis model menyertakan atribusi SHAP/LIME; tanpa atribusi = tidak ditampilkan sebagai hipotesis (ADR-0006) |
| 4 | Modular dan skalabel | Importer, enricher, dan model sebagai plug-in berantarmuka tetap (02 §4) |
| 5 | UI/UX kelas enterprise | Design system bersama CiteNalar, tabel padat, aksesibilitas WCAG 2.1 AA (08) |
| 6 | Hanya penilaian yang diotorisasi | Setiap impor wajib terikat pada *Penugasan* dengan catatan otorisasi; v1 tidak memindai apa pun (ADR-0002) |
| 7 | Pemrosesan lokal secara default | Tidak ada panggilan jaringan kecuali pembaruan data intel yang diizinkan pengguna (ADR-0005) |
| 8 | Riset yang dapat direproduksi | Modul Lab menyimpan seed, versi model, hash dataset, konfigurasi (09 §6) |
| 9 | Pisahkan fakta dan hipotesis | Dua kolom status terpisah; laporan punya bagian terpisah (03 §4) |
| 10 | Jangan memalsukan hasil | Tidak ada data contoh yang tampil sebagai hasil nyata; metrik hanya dari eksekusi tercatat |

## 6. Ruang lingkup v1
- Penugasan (engagement) dengan catatan otorisasi dan cakupan.
- Impor hasil pemindaian: SARIF 2.1.0 generik + adaptor alat tertentu (04).
- Normalisasi, deduplikasi, dan korelasi lintas alat.
- Pengayaan intel ancaman secara luring: CWE, KEV, EPSS, OSV (10).
- Hipotesis AI: model XAI-VD lokal + penjelasan SHAP/LIME; abstain bila bukti kurang.
- Validasi manusia dengan alasan wajib dan jejak audit.
- Prioritisasi transparan (ADR-0007).
- Laporan: PDF, HTML, JSON, dan ekspor SARIF berisi status validasi.
- Lab riset: eksperimen M1–Mn, ablation, ekspor metrik.
- Pengaturan, mode luring, audit log, ID/EN, terang/gelap.

## 7. MVP
| Masuk MVP | Ditunda |
|---|---|
| Windows x64 (diuji di T470); macOS arm64 via CI | Windows ARM64, macOS Intel |
| SARIF 2.1.0 generik; Semgrep/Opengrep, Bandit, Trivy, Gitleaks, ZAP (format tradisional JSON/XML) | Burp Suite XML, Nessus, OpenVAS, CycloneDX VEX |
| Dedup dan korelasi berbasis lokasi + CWE + fingerprint | Korelasi semantik lintas SAST–DAST |
| Pengayaan CWE + KEV + EPSS (snapshot luring) | OSV per paket, NVD, CVSS v4 kalkulator lengkap |
| Hipotesis XAI-VD + SHAP (+ LIME bila sesuai model) | Narasi LLM lokal (Ollama) — *Should* |
| Validasi manusia + audit log | Kolaborasi multi-pengguna |
| Laporan PDF/JSON + ekspor SARIF | Templat laporan kustom |
| Lab: baseline aturan, XAI-VD, LLM-judge lokal | Studi pengguna penuh (lihat 09) |

## 8. Bukan tujuan (non-goals) v1
- **Tidak** melakukan pemindaian aktif, eksploitasi, fuzzing, atau lalu lintas jaringan ke target.
- **Tidak** menghasilkan kode eksploit atau payload.
- **Tidak** mengirim kode sumber atau temuan ke layanan AI eksternal.
- **Tidak** mengklaim mendukung platform yang belum diuji.
- **Tidak** menampilkan fitur yang belum dibangun seolah berfungsi; fitur tersebut diberi label **"Direncanakan"** (konvensi CiteNalar).
