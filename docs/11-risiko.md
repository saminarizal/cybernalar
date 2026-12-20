# 11 — Risiko dan Mitigasi

> Status: Draft Phase 0 · P = peluang, D = dampak (R/S/T)

## 1. Teknis
| ID | Risiko | P | D | Mitigasi |
|---|---|---|---|---|
| T1 | .NET MAUI 10 habis dukungan 11 Mei 2027 | — | — | **Ditutup**: CyberNalar pindah ke Avalonia 12 + .NET 10 LTS (ADR-0011). CiteNalar tetap perlu migrasi sebelum Mei 2027 |
| T2 | Kompatibilitas MudBlazor dengan .NET 11 | — | — | **Tidak relevan lagi**: UI memakai Avalonia (ADR-0011), bukan MudBlazor |
| T3 | Spesifikasi model XAI-VD belum diketahui (bahasa, format, ukuran) | T | T | D3 di awal Phase 1; plug-in dirancang agnostik |
| T4 | SHAP (Kernel/Partition) lambat di CPU T470 untuk model teks | S | S | Pakai explainer yang sesuai jenis model (Tree/Linear SHAP bila klasik); hitung on-demand dan cache |
| T5 | Variasi skema keluaran alat antar-versi | T | S | Fixture per versi; importer mencatat versi alat; gagal secara jelas, bukan diam |
| T6 | Tidak ada Mac untuk uji | T | S | Sama seperti CiteNalar: build CI, uji di perangkat pinjaman sebelum klaim dukungan |
| T7 | Ukuran installer (Python + model) | S | S | Pola CiteNalar: satu installer lengkap per OS |

## 2. Riset
| ID | Risiko | P | D | Mitigasi |
|---|---|---|---|---|
| R1 | Kebaruan tumpang tindih dengan banyak karya LLM-FP-filtering 2025–2026 | T | T | SLR + persempit ke N1+N2 (lokal, dapat dijelaskan); persetujuan pembimbing (D11) |
| R2 | Benchmark sintetis kurang mewakili kode nyata | T | S | Tambah subset proyek nyata beranotasi |
| R3 | Kebocoran data latih–uji | S | T | Pisahkan split berdasarkan proyek/kasus; dokumentasikan |
| R4 | LLM-judge sudah "melihat" OWASP Benchmark | S | S | Laporkan sebagai ancaman validitas; tambah data tak terpublikasi |
| R5 | Studi pengguna butuh etika dan peserta | S | R | N4 opsional |

## 3. Hukum dan etika
| ID | Risiko | Mitigasi |
|---|---|---|
| L1 | Aturan Semgrep berlisensi Semgrep Rules License (internal saja) | CyberNalar tidak membundel aturan; hanya membaca hasil |
| L2 | Penyalahgunaan untuk menilai sistem tanpa izin | Import-only, Engagement wajib dengan catatan otorisasi, peringatan di luar cakupan |
| L3 | Laporan berisi data sensitif klien | Lokal, ekspor terenkripsi opsional, tidak ada telemetri |
| L4 | Nama "CyberNalar" bentrok merek | D1: cek PDKI/DJKI sebelum branding publik |

## 4. Jadwal
| ID | Risiko | Mitigasi |
|---|---|---|
| J1 | Dikerjakan paralel dengan CiteNalar dan naskah tesis | D12: tetapkan prioritas dan kapasitas per minggu |
| J2 | Scope creep (DAST aktif, multi-pengguna) | Non-goals v1 di 01 §8 |
