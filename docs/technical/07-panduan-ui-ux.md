# 07 — UI/UX Design Guidelines

> Sumber desain: berkas Figma `bwELeYGiG9mQt9jCYYdia2` (design system dan layar hi-fi) · Arah visual awal: [docs/08](../08-desain-ui-ux.md) · Token: [design-system/tokens.json](../../design-system/tokens.json)

## 1. Aturan dasar
1. **Desain yang disetujui tidak didesain ulang sepihak.** Komponen dan layar mengikuti frame Figma. Setiap penyimpangan dicatat beserta alasannya dan memerlukan persetujuan pemilik (AUD-17).
2. **Logo resmi tanpa perubahan.** Bentuk, tipografi, dan warna tetap. Berkas turunan dibangkitkan oleh `scripts/build_brand_assets.py`, dan CI memeriksa kesesuaiannya dengan artwork resmi (`assets/brand/original`).
3. **Tidak ada gaya hardcoded.** Warna, spasi, radius, ukuran, tipografi, dan elevasi diambil dari token. Literal di `Views/` adalah utang teknis (AUD-15).
4. **Status tidak bergantung pada warna saja.** Keparahan, validasi, dan hipotesis selalu disertai teks, dan ikon bila relevan.
5. **Hipotesis AI dibedakan secara visual dari keputusan manusia.** Hipotesis memakai lencana ungu berlabel "Hypothesis:". Validasi memakai lencana status, misalnya "Not reviewed" atau "Confirmed".
6. **Fitur yang belum ada ditandai jujur.** Kontrol dinonaktifkan dengan tooltip yang menyebut alternatifnya. Teks antarmuka tidak boleh menyebut kemampuan yang belum ada (AUD-04).

## 2. Token desain
Sumber tunggal: `design-system/tokens.json`, diekspor dari variabel Figma (koleksi 02 Theme, 03 Dimensions, 04 Motion). Setelah token diubah, jalankan `scripts/build_tokens.py` untuk membangkitkan `Styles/Tokens.g.axaml` dan `Typography.g.axaml`. CI menjalankan `--check`, yang juga memeriksa kontras WCAG AA setiap pasangan teks dan latar.

| Kelompok | Isi |
|---|---|
| `brand` | `navy`, `green`, `greenOnLight` dari logo |
| `color` | `bg/*` (canvas, surface, raised, subtle, hover, disabled), `text/*`, `border/*`, keparahan, validasi, hipotesis, status; varian terang dan gelap |
| `spacing` | 2, 4, 6, 8, 12, 16, 20, 24, 32, 40, 48, 64 |
| `radius` | 4, 8, 12, 16, 24, full |
| `stroke`, `size`, `motion`, `elevation` | Garis, ukuran kontrol, durasi dan easing, bayangan |
| `typography` | Skala `display-xl`, `h1`, `h2`, `h3`, `body-large`, `body`, `body-small`, `label`, `label-small`, `code`, `code-small`, `metric`, `table`, `overline` |

Fon: Inter untuk antarmuka, JetBrains Mono untuk kode, path, dan hash. Keduanya berlisensi OFL-1.1 dan dibundel. Ikon dibangkitkan dari ekspor Figma ke `Styles/Icons.g.axaml` oleh `scripts/build_icons.py --check`.

## 3. Komponen
Pustaka komponen (`Controls/`, `Styles/Controls.axaml`): Button (gaya bawaan, primary, ghost, danger, link, dan icon; status normal, pointerover, pressed, focus-visible, disabled), NavItem, StatusBadge (keparahan, validasi, hipotesis AI), FormField, NotificationBar, MetricCard, EmptyState, PageHeader, ToneBar, Icon, BrandLogo, modal dan dialog konfirmasi, drawer, toast, palet perintah, dan tabel temuan. Layar baru disusun dari komponen ini. Komponen baru dibuat dulu di Figma.

## 4. Pola layar
| Pola | Aturan |
|---|---|
| Kerangka | Sidebar kiri (logo, proyek aktif, menu, status engine), bilah atas (breadcrumb, pencarian `Ctrl K`, penanda Offline, notifikasi, tema), area kerja |
| Kepala halaman | Judul `h1`, satu kalimat penjelasan, aksi utama di kanan |
| Kartu metrik | Angka dari basis data; label menjelaskan dasar angka, misalnya "human decision, not yet fixed" |
| Formulir | Label di atas kontrol, tanda `*` untuk wajib, petunjuk di bawah; tombol simpan nonaktif sampai syarat terpenuhi, dengan penjelasan alasannya |
| Keadaan kosong | Ajakan bertindak dan penjelasan mengapa langkah itu perlu |
| Tindakan berdampak | Dialog konfirmasi yang menyebut akibatnya; tombol bahaya bergaya `danger` |
| Notifikasi | Toast untuk hasil tindakan, misalnya "Report version frozen."; galat yang diharapkan menjadi toast, galat lain dicatat di log |
| Tema | Terang, gelap, atau ikuti sistem; kepadatan tabel nyaman atau padat |

## 5. Penulisan teks antarmuka
- Bahasa Inggris (keputusan rc.2), kalimat biasa (sentence case), kata kerja aktif pada tombol: "Save project", "Import tool results", "Calculate ranking".
- Nama tindakan konsisten di seluruh alur. Contohnya tombol **Save as frozen version** diikuti toast "Report version frozen."
- Pesan galat menyebut apa yang terjadi dan cara memperbaikinya, tanpa permintaan maaf dan tanpa kode internal.
- Label status memakai nama domain, bukan kode basis data (DEF-QA-04).
- Hindari rujukan ke fase pengembangan, seperti "this phase" atau "next phase" (AUD-14).

## 6. Aksesibilitas
Target WCAG 2.1 AA.
- Diuji otomatis: kontras (`tools/qa/contrast.py`, `build_tokens.py --check`) serta nama aksesibel dan fokus untuk semua kontrol yang tampil (`AccessibilityTests`).
- Belum diuji oleh manusia: pembaca layar dan navigasi papan ketik penuh (AUD-10).

## 7. Verifikasi visual
Uji UI headless menangkap 29 layar dalam dua tema pada 1440 × 900 (ditambah ukuran lain untuk sebagian layar), dan tangkapan layar dicetak di log CI. Perbandingan dengan Figma ada di [docs/desktop-report.md](../desktop-report.md), [docs/ai-engine-report.md](../ai-engine-report.md) §4, dan [docs/reporting-remediation-report.md](../reporting-remediation-report.md) §4. Gambar acuan ada di `tests/visual/figma-reference/`.
