# Laporan fase aplikasi desktop (Avalonia)

Tanggal: 20 Desember 2026 · Cabang: `feat/avalonia-desktop` · Belum digabung ke `main`.

## Yang dibangun

- **Struktur repositori** sesuai permintaan: `src/{CyberNalar.Domain, CyberNalar.Application,
  CyberNalar.Infrastructure, CyberNalar.Desktop}`, `engines/{security, ai, risk}`, `tests/`, `docs/`, `assets/`,
  `scripts/`. Proyek MAUI Phase 1 dan `CyberNalar.Shared` dihapus; engine Python dipindah ke `engines/security`.
  `engines/risk` berisi README yang menunjuk ke implementasi .NET (ADR-0018); `engines/ai` direncanakan.
- **Konfigurasi**: DI per lapisan dengan validasi graf saat start, `appsettings.json` + variabel lingkungan
  `CYBERNALAR_*` + argumen (`--data-root`, `--smoke-test`), log terstruktur Serilog (CLEF, rotasi harian),
  penanganan galat terpusat (galat yang diharapkan → toast; lainnya → log), migrasi SQLite tertanam dengan
  verifikasi checksum dan cadangan pra-migrasi, navigasi berbasis ViewModel, tema gelap/terang/sistem,
  kepadatan tabel, budaya id-ID, paket terpusat dengan lock file, CI tiga OS.
- **Figma ke kode**: token warna, spasi, radius, ukuran, tipografi, elevasi, dan ikon dihasilkan dari ekspor
  variabel dan komponen Figma; Fluent theme diisi dari token yang sama. Logo memakai berkas turunan dari artwork
  resmi tanpa mengubah bentuk atau tipografi. Pustaka komponen: Button (4 gaya, 5 status), Navigation item,
  StatusBadge (severity, validasi, hipotesis AI), FormField, NotificationBar, MetricCard, EmptyState,
  PageHeader, ToneBar, Icon, BrandLogo, modal, drawer, toast, palet perintah, tabel temuan.
- **Fitur**: splash; sambutan dan pengenalan; penyiapan workspace; ikhtisar; proyek (buat, ubah, arsipkan);
  pendaftaran aset dengan kemampuan asesmen per jenis aset (aplikasi web, artefak desktop, repositori kode, API,
  manifest dependensi, konfigurasi); otorisasi (catat, cabut); cakupan; asesmen dan riwayatnya; navigasi temuan
  (filter, halaman, detail, provenance); bukti (catatan, lampiran, verifikasi hash); pencarian global (Ctrl+K);
  preferensi; informasi basis data lokal dan migrasi; cadangan polos atau terenkripsi; pemulihan tervalidasi;
  verifikasi rantai audit.

Rincian kode: [architecture/desktop-code.md](architecture/desktop-code.md).

## Bukti verifikasi

CI `build-desktop` run 50581436545 (commit `fix(desktop): penyesuaian visual terhadap Figma…`), semua job hijau:

| Pemeriksaan | Linux (ubuntu-latest) | Windows (windows-latest) | macOS (xcode-27) |
|---|---|---|---|
| Build Release, restore locked mode | lulus | lulus | lulus |
| Uji unit + integrasi (`CyberNalar.Tests`) | 68 lulus | 68 lulus | 68 lulus |
| Uji UI headless (`CyberNalar.Desktop.Tests`) | 14 lulus | 14 lulus | 14 lulus |
| Peluncuran asap aplikasi | layar pertama `WelcomeViewModel` (Xvfb) | layar pertama `WelcomeViewModel` | layar pertama `WelcomeViewModel` |
| Token, ikon, aset merek, skema DB, kontrak IPC | lulus (job `design-and-contracts`) | — | — |

Yang diuji otomatis: persistensi setelah aplikasi dibuka ulang, atomisitas pembuatan proyek + aset pertama,
nama proyek unik, entri audit untuk setiap perubahan dan deteksi perubahan log di luar aplikasi, trigger yang
menolak UPDATE log audit, aturan otorisasi untuk cakupan dan asesmen, kueri dan filter temuan, dasbor dan
pencarian dari baris nyata, integritas berkas bukti, cadangan polos dan terenkripsi (frasa sandi salah ditolak),
penolakan cadangan dari workspace lain, preferensi yang rusak kembali ke bawaan, alur pertama kali lewat layar,
navigasi ke semua modul yang dibangun, pergantian tema, galat yang diharapkan menjadi notifikasi, cadangan dan
pemulihan dari layar, fon Inter 400/500/600 ter-resolve dengan bobotnya, serta render 17 layar pada
1280×800, 1440×900, 1920×1080 dalam tema gelap dan terang.

**Batas klaim:** hasil Windows dan macOS di atas adalah build, uji otomatis, dan peluncuran asap di runner CI.
Aplikasi belum diuji manual di Windows maupun macOS; dukungan kedua OS belum diklaim.

## Perbandingan visual dengan Figma

Tangkapan layar CI (Linux, 1440×900) dibandingkan dengan frame hi-fi di halaman "06 — Desktop screens · hi-fi".
Perbedaan yang tidak disengaja dan sudah diperbaiki: tinggi pemicu pencarian di top bar, kartu metrik tidak rata
kanan, aksi banner di tengah, bilah grafik yang menimpa angka, lencana validasi tanpa ikon, kartu tabel temuan
yang memanjang sampai bawah, format tanggal bahasa Inggris, breadcrumb ganda di halaman proyek, lebar modal.

Perbedaan yang disengaja (data atau modul belum ada; tidak ada data contoh):

| Layar | Figma | Aplikasi | Alasan |
|---|---|---|---|
| Ikhtisar | Kartu remediasi, prioritas dengan skor, tombol Impor hasil aktif | Kartu status validasi; kartu prioritas menjelaskan skor belum dihitung; Impor hasil nonaktif | Modul remediasi, risiko, dan importer belum dibangun |
| Temuan | Kotak centang per baris, nomor halaman, ekspor SARIF | Tanpa kotak centang, halaman sebelumnya/berikutnya, ekspor nonaktif | Belum ada aksi massal; ekspor dibangun dengan modul laporan |
| Detail temuan | Penampil kode, tab Bukti/Penjelasan AI/Validasi/Riwayat, formulir validasi | Deskripsi, provenance, bukti, panel ringkas dengan validasi dan AI terpisah | Kode sumber dan hipotesis berasal dari importer dan engine yang belum ada |
| Bukti | Tab jenis bukti | Filter jenis dan proyek | Fungsi sama; tab menunggu bukti impor |
| Preferensi | Zona berbahaya (hapus permanen proyek arsip) | Tidak ditampilkan; ditambah info basis data, migrasi, daftar cadangan, pemulihan | Penghapusan permanen dibangun bersama kebijakan retensi |
| Riwayat asesmen | Grafik temuan baru per impor, perbandingan rilis | Linimasa asesmen | Belum ada impor |
| Asesmen baru | Pengaturan analisis AI aktif | Kartu AI nonaktif dengan penjelasan | Engine analisis belum ada |
| Proyek baru | Jenis izin SAST/DAST/SCA, satu bidang rentang tanggal | Lima jenis asesmen, dua pemilih tanggal | Domain mendukung lima jenis |
| Pengenalan | Hanya langkah 2 yang didesain | Langkah 1 dan 3 memakai komponen yang sama | Konten langkah lain belum ada di Figma |

Lembar perbandingan berdampingan dikirim bersama laporan ini; gambar acuan Figma ada di
`tests/visual/figma-reference/`.

## Keterbatasan dan langkah berikutnya

1. Importer hasil alat (SARIF, ZAP, Trivy, OSV) dan korelasi — mengisi temuan, provenance, dan bukti impor.
2. Validasi manusia (keputusan + alasan), lalu skor risiko untuk temuan terkonfirmasi (ADR-0018).
3. Analisis AI lokal dengan SHAP/LIME (`engines/ai`), remediasi, laporan dan ekspor SARIF.
4. Uji manual di Windows 10/11 dan macOS 14+ sebelum mengklaim dukungan; audit aksesibilitas pembaca layar.
5. Penyimpan rahasia OS (`ISecretStore`) belum punya implementasi di Avalonia; tidak ada fitur yang menyimpan
   kunci API pada fase ini.
6. Penghapusan permanen proyek arsip sesuai retensi workspace.
