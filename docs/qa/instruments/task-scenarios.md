# Skenario Tugas Uji Usabilitas

Untuk uji usabilitas berbasis tugas (moderated, think-aloud). Peserta: analis keamanan aplikasi atau mahasiswa
keamanan siber yang belum pernah memakai CyberNalar. Workspace uji disiapkan moderator dengan
`tests/sample-apps/vuln-python` dan laporan Bandit/Semgrep dari folder `tests/CyberNalar.Tests/Fixtures`.
Model AI: Ollama lokal (mis. qwen3:4b) atau rekaman; sebutkan yang dipakai di formulir sesi.

Setiap tugas dicatat: selesai (ya/tidak/dibantu), waktu (detik, dari selesai membaca tugas sampai peserta berkata
selesai), jumlah kesalahan (aksi yang harus dibatalkan atau mengarah ke layar salah), jumlah bantuan moderator,
dan kutipan think-aloud. Batas waktu per tugas: 8 menit; lewat batas = tidak selesai.

| ID | Tugas (dibacakan ke peserta) | Kriteria selesai | Layar |
|---|---|---|---|
| T1 | "Buat proyek baru untuk aplikasi *Portal Akademik* milik Biro TI. Izin asesmen diberikan Kepala Biro TI untuk SAST selama satu bulan." | Proyek tersimpan dengan pemberi izin, masa berlaku, jenis SAST, dan pernyataan izin dicentang | 07 |
| T2 | "Batasi asesmen hanya ke folder `src/`, kecuali folder uji `src/tests/`." | Dua aturan cakupan: Termasuk `src/**`, Kecuali `src/tests/**` | 08 |
| T3 | "Buat asesmen SAST dan impor laporan Bandit yang ada di folder Unduhan." | Impor selesai; jumlah temuan tampil | 09, 10 |
| T4 | "Cari temuan SQL injection paling parah dan periksa bukti yang mendukungnya. Tambahkan catatan hasil reproduksi Anda." | Detail temuan terbuka; catatan bukti tersimpan | 12, 13, 14 |
| T5 | "Lihat analisis AI untuk temuan itu. Apakah AI menganggapnya positif benar? Rujukan apa yang dipakai?" | Peserta menyebut hipotesis dan minimal satu rujukan, dan menyatakan bahwa itu bukan keputusan validasi | 15 |
| T6 | "Putuskan status temuan ini sebagai terkonfirmasi, dengan alasan dan bukti." | Keputusan Terkonfirmasi tersimpan dengan alasan ≥ 20 karakter dan bukti | 13 atau 16 |
| T7 | "Temuan mana yang sebaiknya diperbaiki lebih dulu? Mengapa?" | Peserta membuka prioritas (Ikhtisar/Analis AI) dan menyebut 1–3 temuan teratas beserta alasannya | 05, 15 |
| T8 | "Buat item remediasi untuk temuan terkonfirmasi, tugaskan ke Tim Backend, tenggat minggu depan. Lalu tandai sudah diperbaiki dan selesaikan dengan bukti." | Item dibuat; status sampai Terselesaikan lewat verifikasi bersetuju | 18 |
| T9 | "Buat laporan teknis untuk pemilik aset, tanpa temuan yang ditolak, simpan versinya, dan ekspor ke PDF." | Versi tersimpan; berkas PDF ada di riwayat ekspor | 19, 20 |

Pertanyaan pasca-tugas (Single Ease Question, 1–7): "Secara keseluruhan, seberapa mudah tugas ini?"
