# Laporan Evaluasi Usabilitas CyberNalar

> 2026-12-23 · Branch `feat/qa-evaluation` · Bahan: tangkapan layar 1440×900 terang/gelap dari uji UI di CI (data dibuat lewat use case), kode tampilan, dan uji regresi usabilitas.

## 1. Status ringkas
| Metode | Status | Catatan |
|---|---|---|
| Evaluasi heuristik (Nielsen, 10 heuristik) | **Dilakukan**, satu evaluator (Claude) | Bukan pengganti 3–5 evaluator manusia; temuan perlu dikonfirmasi |
| Uji usabilitas berbasis tugas | **Belum dilakukan** — tidak ada peserta | Skenario T1–T9 dan protokol siap: [instruments](instruments/) |
| System Usability Scale | **Belum ada skor** — tidak ada responden | Alat hitung `tools/qa/sus_score.py` diuji dengan vektor rumus, bukan jawaban peserta |
| Tingkat penyelesaian, waktu tugas, tingkat kesalahan, kepuasan | **Belum ada data** | Diisi dari `tasks.csv` dan `sus.csv` setelah sesi nyata |

Tidak ada angka usabilitas pengguna di laporan ini. Bagian 5 adalah templat yang harus diisi dari sesi nyata.

## 2. Metode heuristik
Setiap layar utama (05–24, 31) dan alur T1–T9 ditelusuri terhadap 10 heuristik Nielsen. Keparahan memakai skala
0–4 (0 bukan masalah, 1 kosmetik, 2 minor, 3 mayor, 4 bencana). Dua temuan diverifikasi dengan uji otomatis
yang dieksekusi di CI (kolom "Bukti").

## 3. Temuan heuristik
| ID | Heuristik | Layar | Masalah | Keparahan | Bukti | Usulan |
|---|---|---|---|---|---|---|
| UX-01 | H1 Visibilitas status, H2 Kesesuaian | 12, 13 | Kolom "Skor" daftar temuan selalu "—" dan detail menulis "skor prioritas belum dihitung (prio-v1 direncanakan)" walaupun peringkat prioritas sudah dapat dihitung di Analis AI. Kueri membaca tabel `risk_scores` yang tidak pernah ditulis aplikasi | 3 | Kode `FindingQueries.cs` (sub-kueri `risk_scores`), DEF-QA-05 | Baca peringkat terakhir `priority_rankings`; hapus teks "direncanakan" |
| UX-02 | H4 Konsistensi | 12, 13 | Status remediasi sesudah migrasi 0004 (`pending_verification`, `resolved`, `accepted_risk`) tampil sebagai kode basis data mentah | 3 | `UsabilityRegressionTests.Finding_list_shows_a_label…`, DEF-QA-04 | Pakai `RemediationWorkflow.Label` |
| UX-03 | H3 Kendali pengguna | 19, 20 | Tombol "Kembali" dari pratinjau mengosongkan pengaturan penyusun dan kembali ke "Laporan baru"; pratinjau berikutnya membuat laporan kosong baru lagi | 3 | `UsabilityRegressionTests.Report_builder_keeps_settings…`, DEF-QA-06 | Kirim `ReportPreviewTarget` kembali ke penyusun dan pulihkan kustomisasi |
| UX-04 | H4 Konsistensi, H5 Pencegahan kesalahan | 13, 16 | Status "Perbaikan terverifikasi" dapat dipilih langsung di validasi, terpisah dari verifikasi remediasi; item remediasi dapat tetap Terbuka sementara temuannya sudah "diperbaiki" | 2 | Pengamatan layar 16 dan `ValidationPolicy` | Arahkan ke item remediasi, atau tampilkan peringatan bila ada item terbuka |
| UX-05 | H9 Pemulihan dari kesalahan | 15, 16 | Model AI mati/terputus dilaporkan `retriable: false`, sehingga UI tidak dapat menawarkan "coba lagi" untuk gangguan sementara | 2 | `test_job_error_marks_transient_model_failures_as_retriable` (xfail strict), DEF-QA-01 | Pisahkan kode gangguan koneksi dari kredensial ditolak/model tidak ada |
| UX-06 | H1, H10 Bantuan | 12 | Tombol "Ekspor SARIF" nonaktif dengan tooltip "dibangun bersama modul laporan pada fase berikutnya", padahal modul laporan sudah ada tanpa SARIF | 1 | `FindingsView.axaml` | Perbarui tooltip atau sembunyikan |
| UX-07 | H7 Efisiensi | 18 | Papan remediasi tanpa seret-lepas atau aksi massal; setiap perubahan status lewat halaman detail | 1 | Pengamatan | Pertimbangkan aksi cepat di kartu (tanpa melewati verifikasi) |
| UX-08 | H6 Pengenalan | 18 detail | Kartu "Verifikasi perbaikan" hanya muncul di status Menunggu verifikasi; pengguna baru dapat mencari tombol "Terselesaikan" | 1 | Pengamatan; petunjuk teks sudah ada | Tampilkan langkah alur (Terbuka → … → Terselesaikan) di kepala halaman |
| UX-09 | H4 | 18 | Enam kolom ditata 3 × 2, bukan satu baris kanban seperti Figma 18 | 1 | Keputusan tata letak (lebar 1280 px) | Uji dengan peserta: apakah urutan dibaca benar |

Kekuatan yang teramati: gerbang otorisasi sebelum menyimpan proyek (pencegahan kesalahan); label "Hipotesis AI, bukan bukti" konsisten di semua layar AI; status validasi selalu menyebut "keputusan manusia"; format impor yang didukung tertulis di layar impor; kontras teks semua token lulus WCAG AA (lihat [test-execution-report](test-execution-report.md) §4).

## 4. Aksesibilitas otomatis
Ringkasan hasil `AccessibilityTests` dan `tools/qa/contrast.py`: lihat [test-execution-report](test-execution-report.md) §4. Uji pembaca layar dan navigasi papan ketik penuh oleh manusia belum dilakukan.

## 5. Templat hasil uji tugas dan SUS (diisi setelah sesi)
| Tugas | Peserta | Tingkat selesai | Median waktu (s) | Kesalahan/peserta | Bantuan | SEQ median |
|---|---|---|---|---|---|---|
| T1–T9 | — | — | — | — | — | — |

| SUS | n | Rerata | SD | Median | Min–maks |
|---|---|---|---|---|---|
| Total | — | — | — | — | — |

## 6. Keterbatasan
Satu evaluator, bukan manusia, menilai dari tangkapan layar statis dan kode; perilaku hover, fokus, dan waktu
respons nyata tidak dirasakan. Keparahan adalah penilaian evaluator, bukan hasil pengamatan pengguna.
