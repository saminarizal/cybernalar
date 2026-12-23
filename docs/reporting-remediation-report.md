# Laporan — Modul laporan, remediasi, dan ikhtisar CyberNalar

> Tanggal: 2026-12-23 · Branch: `feat/reporting` (dari `feat/ai-engine`) · Migrasi 0004 · Belum di-merge ke `main`.
> PR #3 (`feat/avalonia-desktop`), `feat/security-engine`, dan `feat/ai-engine` juga belum di-merge.

## 1. Ringkasan
Tiga modul dibangun dari skema sampai layar: penyusun laporan berversi (17 bagian, 4 templat, ekspor PDF/DOCX/JSON/CSV dari isi beku dengan hash), pelacakan remediasi (6 status, verifikasi berbukti dengan persetujuan analis, buka kembali, riwayat dan audit), dan ikhtisar yang seluruh angkanya dibaca dari basis data workspace. Temuan tervalidasi manusia, hasil alat yang belum diverifikasi, dan hipotesis AI dipisahkan di semua format. Keputusan: [ADR-0023](adr/0023-laporan-berversi-dari-isi-beku.md), [ADR-0024](adr/0024-alur-remediasi-dengan-verifikasi-dan-persetujuan.md). Rincian fungsi: [17](17-laporan-dan-remediasi.md).

## 2. Yang dibangun
| Bagian | Isi |
|---|---|
| Skema (0004) | `remediation_tasks` dibangun ulang (6 status, penanggung jawab, prioritas, tenggat, progres, tinjau ulang risiko), `remediation_status_history`, `remediation_notes`, `remediation_verifications` + bukti; `reports`, `report_versions` (isi JSON + SHA-256), `report_version_items`, `report_exports`; trigger: resolved wajib verifikasi disetujui dengan bukti untuk setiap temuan terkait, bukti harus milik temuan terkait, tabel jejak append-only. Data lama dipetakan (`verified` → `pending_verification`, `risk_accepted` → `accepted_risk`). |
| Domain | `RemediationWorkflow` (transisi, panjang alasan, aturan verifikasi dan risiko diterima), `ReportCatalog` (bagian, templat, format), `ReportRedactor` (rahasia, token, PEM, kredensial URL, path lokal, email, host internal, pemotongan). |
| Aplikasi | `RemediationService` (terhubung ke keputusan validasi: risiko diterima, perbaikan terverifikasi, buka kembali), `ReportBuilder` (murni), `ReportService` (pratinjau, versi, verifikasi hash saat dibaca, ekspor), metrik ikhtisar. |
| Infrastruktur | Repositori remediasi/laporan beraudit, sumber data laporan dalam satu transaksi baca, penyimpan berkas ekspor (tidak menimpa), renderer PDF (SkiaSharp), DOCX (Open XML SDK), JSON, CSV (penangkal injeksi formula). |
| Desktop | Ikhtisar (Figma 05, ditambah baris validasi, cakupan, status AI, aktivitas), Papan remediasi (18), Detail item remediasi, Penyusun laporan (19), Pratinjau laporan dengan versi, ekspor, dan riwayat ekspor (20). Menu Remediasi dan Laporan tidak lagi berstatus "direncanakan". |

## 3. Pengujian
- **.NET (CI Linux, Windows, macOS):** 133 tes unit/integrasi lulus, termasuk 4 tes integrasi baru dan 7 tes domain baru (20 kasus `InlineData`). Tes integrasi memakai hasil Bandit nyata yang diimpor lewat pipeline: remediasi tidak bisa selesai tanpa temuan tervalidasi, bukti, dan persetujuan; penolakan bukti kembali ke Dikerjakan; buka kembali mengembalikan temuan ke Terkonfirmasi; risiko diterima butuh pemilik dan tanggal ke depan; laporan memisahkan tiga kelompok, rahasia `Rahasia123!` dan path workspace tidak muncul, PDF dibaca kembali dengan PdfPig (halaman, teks "Halaman x dari y", logo), DOCX dengan Open XML SDK (16 heading bagian, 1 gambar logo), JSON memuat hash isi, CSV ber-BOM dengan header dan jumlah baris sesuai; versi lama tidak berubah setelah versi baru; metrik ikhtisar cocok dengan data yang disisipkan.
- **UI headless:** 14 tes lulus; navigasi ke semua modul; tangkapan layar 3 ukuran × 2 tema untuk layar 05, 18, 18-detail, 19, 20 (draf dan versi). Data layar dibuat lewat use case (keputusan validasi, item remediasi, versi laporan, ekspor PDF dan DOCX). Berkas ekspor dari uji UI diperiksa secara visual (PDF 8 halaman; DOCX dibuka di LibreOffice).
- **Skema:** `tools/db/test_schema.py` — 47 tabel, integrity dan foreign key bersih, data lama 0004 terpindah, trigger menolak resolved tanpa verifikasi.
- **macOS:** semua job lulus di commit `5afbb08` (fitur lengkap). Commit sesudahnya (tata letak papan, lock file, DOCX tanpa pemisah halaman, dokumen) lulus di Linux dan Windows; job macOS untuk commit itu masih antre saat laporan ini ditulis.
- Bug yang ditemukan dan diperbaiki: otorisasi tanpa hash dokumen membuat penyusunan laporan gagal (kolom nullable dibaca sebagai wajib); papan 6 kolom meluap horizontal dan bilah progres kehilangan lebar; DOCX memecah halaman di setiap bagian (18 halaman, banyak ruang kosong).

## 4. Perbandingan dengan Figma
Komponen dan teks mengikuti frame 05/18/19/20. Penyesuaian isi yang dicatat (tanpa mendesain ulang komponen): enam kolom status remediasi disusun 3 × 2 (Figma: 4 kolom); format ekspor PDF/DOCX/JSON/CSV menggantikan tombol SARIF/HTML; temuan belum diverifikasi dapat disertakan di bagian terpisah berlabel (Figma 19 menyatakan tidak pernah masuk — sekarang opsi, aktif di templat teknis); baris kartu tambahan di Ikhtisar untuk validasi, cakupan, status AI, dan aktivitas. Layar detail remediasi tidak punya frame Figma; dibangun dari komponen pustaka yang disetujui.

## 5. Keterbatasan
Lihat [17 §4](17-laporan-dan-remediasi.md#4-keterbatasan-yang-diketahui): persetujuan oleh analis yang sama (tanpa pemisahan tugas), belum ada verifikasi otomatis lewat impor ulang, tanpa SARIF/HTML, PDF tanpa hyphenation/daftar isi bertautan, DOCX tanpa font tertanam, penyamaran berbasis pola, KEV/EPSS belum ada, Windows dan macOS hanya diuji di CI.
