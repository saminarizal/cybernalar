# Laporan Eksekusi Uji

> 2026-12-23 · Branch `feat/qa-evaluation`. Semua angka di bawah berasal dari eksekusi yang tercatat: log CI GitHub Actions (ringkasan TRX oleh `tools/qa/trx_summary.py`, salinan di [evidence/](evidence/)) atau eksekusi lokal yang keluarannya disimpan di [evidence/](evidence/). Tidak ada hasil yang diisi manual.

## 1. Ringkasan
| Rangkaian | Linux | Windows | macOS | Catatan |
|---|---|---|---|---|
| .NET unit/integrasi/fungsional (152 uji) | 151 lulus, 1 gagal | 150 lulus, 1 gagal, 1 dilewati | 151 lulus, 1 gagal | Gagal: DEF-QA-02. Dilewati di Windows: DEF-QA-10 (gagal di run Windows sebelumnya, `51347462938`) |
| .NET UI headless (22 uji) | 17 lulus, 5 gagal | 17 lulus, 5 gagal | 17 lulus, 5 gagal | Gagal: DEF-QA-04 (3 kasus), DEF-QA-06, DEF-QA-09 |
| Engine pytest (147 uji) | 146 lulus, 1 xfail | 145 lulus, 1 dilewati, 1 xfail | antre | xfail ketat = DEF-QA-01; dilewati = uji symlink (butuh hak khusus di Windows) |
| Engine pytest luring (lokal, network namespace) | 146 lulus, 1 xfail | — | — | Koneksi ke 1.1.1.1:443 dan pypi.org gagal di dalam namespace (diverifikasi di awal run) |
| Skema SQLite (`tools/db/test_schema.py`) | 69 pemeriksaan lulus (lokal) | — | — | 47 tabel, integrity_check ok, foreign_key_check bersih |
| Alat SUS (`tools/qa/test_sus_score.py`) | 2 lulus (lokal) | — | — | Vektor rumus, bukan data peserta |
| Peluncuran asap aplikasi | lulus (Xvfb) | lulus | lulus | `--smoke-test` |
| Pemindaian paket rentan .NET | tidak ada | tidak ada | tidak ada | `dotnet list package --vulnerable --include-transitive` |

Run CI: desktop `51348809216` (commit `1a2d20e`), engine `51348891988` (commit `dc81251`), engine sebelumnya `51343119680` (commit `ae3dc70`, lulus di ketiga OS termasuk macOS).

Uji yang mendeteksi cacat terbuka dijalankan di langkah "Known defects (explicit tests)" (xUnit `Explicit`) setelah gagal di eksekusi pertama, dan tetap dieksekusi di setiap run. Kegagalan di tabel di atas berasal dari langkah itu.

## 2. Skenario gagal
| Skenario | Kasus | Hasil |
|---|---|---|
| Laporan asesmen tidak valid (terpotong 10/50/97%, 20 blob acak, format tak didukung, JSON berbahaya) | TC-IMP-05…09, TC-FAIL-10, TC-FAIL-11 | Lulus — ditolak dengan kode bertipe, tanpa impor sebagian |
| Bukti rusak / hilang | TC-FAIL-01, TC-FAIL-02 | Lulus — integritas "Gagal", ditandai di laporan |
| Bukti rusak dipakai untuk keputusan | TC-FAIL-03 | **Gagal** — keputusan diterima (DEF-QA-02) |
| Model AI tidak tersedia, koneksi putus/direset, lambat, respons rusak/terlalu besar | TC-FAIL-05…08 | Lulus |
| Respons AI tidak valid dua kali | TC-AI-05 | Lulus — tercatat `model_output_invalid` |
| Job analisis dengan jaringan hilang di tengah | TC-FAIL-09 | Lulus (job gagal, kode jelas); **xfail** untuk flag retriable (DEF-QA-01) |
| Engine terputus saat analisis dari desktop | TC-FAIL-16 | Lulus — tidak ada analisis tersimpan, validasi tidak berubah |
| Asesmen/impor terputus karena aplikasi berhenti | TC-FAIL-14, TC-FAIL-15 | Lulus — tanpa temuan parsial; laporan dapat diimpor ulang |
| Basis data terkunci | TC-FAIL-12 | Lulus — gagal dalam batas busy_timeout tanpa baris parsial; berhasil setelah kunci dilepas |
| Basis data rusak | TC-FAIL-13 | Lulus di Linux dan macOS; **gagal** di Windows (DEF-QA-10) |
| Ekspor laporan gagal | TC-FAIL-04 | Lulus — tidak ada catatan ekspor/audit; berhasil setelah diperbaiki |
| Gangguan jaringan / luring | TC-OFF-01…03 | Lulus |
| Konsumsi sumber daya | TC-PERF-01…03 | Lulus batas longgar; sensitivitas kuadratik (DEF-QA-07) — [benchmark](performance-benchmark-report.md) |

## 3. Kompatibilitas Windows dan macOS
Build, seluruh uji otomatis, dan peluncuran asap berjalan di Windows (x64) dan macOS (Arm64) di GitHub Actions dengan hasil yang sama seperti Linux, kecuali DEF-QA-10 (Windows) dan uji symlink engine yang dilewati di Windows. **Uji manual di perangkat Windows atau macOS belum dilakukan**; kompatibilitas belum dapat diklaim di luar bukti CI.

## 4. Aksesibilitas
- **Nama aksesibel dan fokus** (`AccessibilityTests`, 22 layar dengan data dari use case, peer otomasi Avalonia): 567 kontrol interaktif yang tampil, 561 bernama (sama di ketiga OS). Pelanggaran: 5 TextBox catatan tinjauan di Analis AI dan 1 ToggleSwitch di editor asesmen (DEF-QA-09). Run pertama juga menandai 5 ListBox "tidak dapat difokuskan"; kriteria lalu direvisi karena fokus papan ketik di daftar Avalonia diterima itemnya (daftar kosong dikecualikan). Kedua hasil disimpan (`evidence/a11y-ubuntu-run1.json`, `evidence/a11y-ubuntu.json`).
- **Kontras WCAG 2.1** (`tools/qa/contrast.py`): 90 pasangan dinilai, 90 lulus (teks ≥ 4,5:1 untuk 22 pasangan deklarasi × 2 tema, 14 pasangan tambahan × 2 tema, 10 warna kertas laporan; non-teks ≥ 3:1 untuk 4 pasangan × 2 tema). Terendah: `status/success` di `status/success-bg` terang 4,52:1; `accent/text` di `bg/raised` terang 4,64:1. `border/default` (1,27–1,71:1) hanya dipakai untuk kartu, baris tabel, dan kontrol nonaktif, jadi dicatat sebagai informasi; batas input memakai `border/strong` (3,77–4,2:1).
- Belum diuji: pembaca layar sungguhan, navigasi papan ketik ujung ke ujung, perbesaran 200%, mode kontras tinggi OS.

## 5. Keamanan
| Pemeriksaan | Hasil |
|---|---|
| Uji keamanan engine (token, host, redaksi, injeksi prompt, path, symlink, XML entity) | Lulus (bagian dari suite pytest) |
| Uji keamanan desktop (pencarian berbahaya ×5, path ekspor dari judul, rahasia di ekspor/audit) | Lulus di ketiga OS |
| Bandit 1.9.4 pada `engines/security/app` (5.552 baris) | 4 temuan rendah: 2× B101 `assert`, B404/B603 `subprocess` dengan argumen tetap. Ditinjau, bukan kerentanan |
| Semgrep 1.190.0 (614 berkas aturan C#, Python, dan rahasia dari semgrep-rules commit `bcee624f…`) pada `src`, engine, `scripts`, `tools` | 16 temuan, semuanya ditinjau: positif palsu atau alat pengembang (lihat [defect-register](defect-register.md) "Ditolak sebagai cacat") |
| pip-audit 2.10.1 pada 77 paket terkunci engine (semua grup) | 1 kerentanan: Pillow 13.0.0 CVE-2026-137940 / GHSA-rr9w-vmjp-9cg9, belum ada versi perbaikan; hanya grup `dev` (lewat pymcdm → matplotlib), tidak dikirim di runtime (DEF-QA-13) |
| Langkah CI "Dependency audit" engine | Gagal di setiap run karena `--strict` menolak paket proyek lokal; `continue-on-error` menyembunyikannya (DEF-QA-12) |
| Paket .NET rentan | Tidak ada (6 proyek) |
| Uji penetrasi / fuzzing berkelanjutan | Belum dilakukan |

## 6. Riset dan usabilitas
- Rekonstruksi dataset riset identik dengan manifest (TC-RES-01): lulus. Metrik lanjutan: [experimental-evaluation-report](experimental-evaluation-report.md).
- Evaluasi heuristik: 9 temuan ([usability-evaluation-report](usability-evaluation-report.md)). Uji tugas dan SUS: **belum dieksekusi** (tidak ada peserta).
