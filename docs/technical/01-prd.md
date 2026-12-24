# 01 — Product Requirement Document

> Produk: CyberNalar 0.2.0 · Pemilik produk: Samin Arizal · Sumber awal: [docs/01](../01-visi-dan-ruang-lingkup.md)

## 1. Ringkasan produk
CyberNalar ("Keamanan Siber yang Bernalar") adalah aplikasi desktop untuk asesmen keamanan aplikasi berbantuan AI. Aplikasi ini mengimpor laporan alat keamanan yang sudah dijalankan pengguna, menyatukannya ke satu model temuan, menawarkan hipotesis AI yang terikat pada bukti, mengurutkan prioritas secara transparan, lalu mengelola validasi, remediasi, dan laporan. Keputusan akhir selalu ada pada analis manusia. Data diolah di perangkat pengguna.

## 2. Masalah
1. Hasil berbagai alat keamanan (SAST, SCA, DAST, IaC, infrastruktur, keamanan LLM) berbeda format, istilah, dan skala keparahan. Penggabungan manual lambat dan rawan salah.
2. Volume temuan pemindai besar dan sebagian adalah positif palsu.
3. Model bahasa besar dapat membantu membaca temuan, tetapi keluarannya bisa salah dan tidak boleh diperlakukan sebagai bukti.
4. Kode sumber dan hasil pemindaian adalah data sensitif yang tidak semestinya dikirim ke layanan awan tanpa izin.
5. Penelitian triase dan prioritisasi dengan LLM membutuhkan alat yang mencatat bukti, versi model, dan keputusan manusia secara dapat direproduksi.

## 3. Pengguna sasaran
| Persona | Kebutuhan utama |
|---|---|
| Analis keamanan aplikasi (internal atau konsultan) | Menyatukan hasil alat, memilah positif palsu, membuat laporan untuk pemilik aset |
| Pengembang atau pemilik aplikasi | Menerima daftar perbaikan berprioritas dengan bukti |
| Peneliti (tesis penulis) | Menjalankan dan mereproduksi eksperimen A–D dengan rekaman lengkap |
| Pengajar atau mahasiswa keamanan siber | Mempelajari alur asesmen yang diotorisasi dengan alat nyata |

## 4. Tujuan produk dan ukuran keberhasilan
| Tujuan | Ukuran | Status 0.2.0 |
|---|---|---|
| Menyatukan hasil alat | Jumlah format laporan yang didukung dan tingkat dukungannya | 22 format; 17 di L3 |
| Memisahkan hipotesis AI dan keputusan manusia | Uji bahwa AI tidak pernah mengubah status validasi | Lulus (REQ-07) |
| Membantu triase | Akurasi, FPR, dan FNR hipotesis terhadap label benchmark | Diukur sekali (B: FPR 0,754, FNR 0,068); belum memadai untuk klaim (AUD-05) |
| Prioritas transparan | Skor dan kriteria dapat diperiksa; analisis sensitivitas tersedia | Terpenuhi; manfaat kriteria kontekstual belum teruji (AUD-06) |
| Data tetap lokal | Tidak ada data keluar tanpa persetujuan | 0 byte keluar perangkat pada eksperimen; mode offline teruji |
| Mudah dipakai | Tingkat selesai tugas dan skor SUS | Belum diukur (AUD-03) |

## 5. Lingkup 0.2.0
Termasuk:

- Workspace lokal SQLite; proyek; otorisasi asesmen dengan masa berlaku; aset (6 jenis); aturan cakupan; asesmen (5 domain) dan riwayatnya.
- Impor 22 format laporan dengan normalisasi, sidik jari, korelasi duplikat, karantina di luar cakupan, dan penyamaran rahasia.
- Temuan, bukti dengan hash SHA-256, validasi manusia berstatus dan beralasan.
- Analisis AI terstruktur (Ollama lokal sebagai bawaan; penyedia jarak jauh dengan persetujuan per proyek), basis pengetahuan RAG berversi, prioritas TOPSIS dan prio-v1 dengan analisis sensitivitas.
- Remediasi enam status dengan verifikasi berbukti dan persetujuan.
- Laporan berversi dari isi beku (4 templat; PDF, DOCX, JSON, CSV).
- Ikhtisar dari basis data, pencarian global, preferensi, cadangan terenkripsi opsional, log audit berantai hash.
- Installer Windows x64 dan DMG macOS Apple Silicon dengan checksum, SBOM, teks lisensi, dan atestasi provenance.

Tidak termasuk (keputusan desain):

- Pemindaian, eksploitasi, atau kontak ke target (ADR-0002).
- Otomasi serangan atau pengujian kredensial.

Belum tersedia (rencana):

- Model klasifikasi lokal dengan penjelasan SHAP/LIME (prinsip 3 di docs/01 digantikan analisis LLM berbasis bukti, ADR-0021).
- Ekspor SARIF, dukungan Mac Intel, tanda tangan kode.

## 6. Batasan produk
Batasan berikut ditetapkan pemilik proyek dan mengikat semua rilis: hanya asesmen yang diotorisasi; pemrosesan lokal secara bawaan; tidak memalsukan hasil, metrik, atau referensi; fitur yang belum selesai ditandai jelas; logo resmi tanpa perubahan; kunci API tidak sebagai teks biasa; layanan lokal tidak dibuka ke jaringan; temuan terverifikasi dipisahkan dari hipotesis AI; klaim platform hanya untuk OS yang diuji; tidak ada klaim rilis, unduhan, kemampuan, atau sertifikasi yang dikarang.

## 7. Asumsi dan ketergantungan
- Pengguna menjalankan alat keamanan sendiri dan memiliki izin asesmen dari pemilik aset.
- Analisis AI membutuhkan Ollama atau server yang kompatibel, dipasang terpisah. Kecepatan bergantung pada perangkat keras; median 152–227 s per temuan di CPU 4 vCPU.
- Isi basis pengetahuan dimuat pengguna dari sumber resmi dan tunduk pada lisensinya.

## 8. Risiko produk
Lihat [docs/11-risiko.md](../11-risiko.md) dan laporan audit. Risiko terbesar saat ini: paket belum bertanda tangan (AUD-01), klaim platform melebihi pengujian (AUD-02), belum ada bukti usabilitas (AUD-03), dan bukti riset belum memadai untuk klaim manfaat RAG dan prioritas kontekstual (AUD-05, AUD-06).

## 9. Rilis
| Versi | Tanggal | Status |
|---|---|---|
| 0.1.0-rc.1 | 23 Des 2026 | Pra-rilis |
| 0.1.0-rc.2 | 23 Des 2026 | Pra-rilis |
| 0.2.0 | 24 Des 2026 | Rilis stabil di GitHub; menurut audit belum memenuhi kriteria siap produksi |
