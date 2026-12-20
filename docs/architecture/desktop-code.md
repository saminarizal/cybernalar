# Kode aplikasi desktop CyberNalar

Dokumen ini menjelaskan susunan kode aplikasi desktop (Avalonia UI, .NET 10) untuk pengembang. Keputusan
arsitektur ada di SDD dan ADR 0011–0018; skema data di `db/migrations/0001_initial_schema.sql` dan
`docs/architecture/data-dictionary.md`.

## Lapisan dan arah dependensi

```
CyberNalar.Desktop ──► CyberNalar.Application ──► CyberNalar.Domain
        │                       ▲
        └──► CyberNalar.Infrastructure ┘
```

| Proyek | Tanggung jawab | Boleh bergantung pada |
|---|---|---|
| `CyberNalar.Domain` | Entitas dan aturan bisnis: `Project`, `AssessmentAuthorization`, `Asset` + `AssessmentCapabilityCatalog`, `ScopeRule` + `ScopeEvaluator`, `Assessment`, `AuditChain`, status temuan dan hipotesis. Pelanggaran aturan dilempar sebagai `DomainRuleException` dengan pesan untuk pengguna. | Tidak ada paket |
| `CyberNalar.Application` | Use case (`ProjectService`, `AssetService`, `ScopeService`, `AssessmentService`, `EvidenceService`, `WorkspaceSetupService`), port (`IProjectRepository`, `IWorkspaceManager`, `IDatabaseMaintenance`, `IContentStore`, …), dan read model untuk layar. | Domain, `Microsoft.Extensions.DependencyInjection.Abstractions` |
| `CyberNalar.Infrastructure` | Implementasi port: SQLite lewat ADO.NET (`Microsoft.Data.Sqlite`), migrasi tertanam, log audit berantai hash, penyimpanan berkas beralamat hash, cadangan terenkripsi, preferensi JSON, host proses engine. | Application, Domain |
| `CyberNalar.Desktop` | Composition root, MVVM (CommunityToolkit.Mvvm), tampilan Avalonia, layanan UI, pustaka komponen, tema. | Semua lapisan |

Registrasi DI ada di lapisannya masing-masing: `AddCyberNalarApplication()` dan
`AddCyberNalarInfrastructure(paths, engine)`. `Hosting/AppHost.cs` menyusunnya bersama konfigurasi, Serilog,
dan layanan presentasi, lalu memvalidasi seluruh graf saat build (`ValidateOnBuild`).

## Alur data

1. ViewModel memanggil use case (mis. `ProjectService.CreateAsync`).
2. Use case memvalidasi aturan domain, lalu memanggil port repositori.
3. Repositori menulis baris data **dan** entri `audit_logs` dalam satu transaksi (`WorkspaceDatabase.WriteAsync`).
   Entri audit dirantai: `entry_hash = SHA-256(prev_hash ‖ medan kanonis)` (`AuditChain`).
4. Use case menerbitkan `DataChange`; ShellViewModel memakai ini untuk memperbarui hitungan di sidebar.
5. Kegagalan yang diharapkan (`DomainRuleException`, `NotFoundException`, `InvalidDataException`, …)
   ditampilkan sebagai toast oleh `UiErrorHandler`; kegagalan lain dicatat ke log dengan pesan umum.

## Workspace lokal

Satu workspace = satu folder:

```
<workspace>/
  workspace.db            SQLite (WAL, foreign_keys=ON, busy_timeout 5000)
  files/authorizations/   dokumen izin, nama = sha256 isi, hanya-baca
  files/evidence/         lampiran bukti, nama = sha256 isi, hanya-baca
  files/imports/          (untuk importer berikutnya)
  backups/                cadangan .db (polos) atau .cnbak (AES-256-GCM, PBKDF2-SHA256 600.000 iterasi)
  tmp/
```

- Folder dibuat dengan mode 0700 di Linux/macOS (`AppPaths.CreatePrivateDirectory`).
- `WorkspaceLayout.Resolve` menolak path relatif yang keluar dari folder workspace.
- Membuka workspace menjalankan migrasi yang tertunda setelah membuat cadangan pra-migrasi; checksum
  migrasi yang sudah diterapkan diverifikasi, dan riwayat yang tidak cocok ditolak.
- Pemulihan cadangan memvalidasi `integrity_check`, versi migrasi, ID workspace yang sama, dan rantai audit
  yang utuh sebelum mengganti basis data; basis data lama disimpan sebagai `pre-restore-*.db`.
- Frasa sandi cadangan hanya berada di memori selama operasi dan tidak disimpan.

Folder data aplikasi (`LocalApplicationData/CyberNalar`, dapat diganti dengan `--data-root` atau
`CYBERNALAR_DATA_ROOT`) berisi `config/preferences.json` (tema, kepadatan tabel, workspace terakhir) dan
`logs/cybernalar-*.clef` (Serilog compact JSON, rotasi harian).

## Presentasi

### Navigasi

- `MainWindowViewModel.Content` memilih layar akar: splash → sambutan / pengenalan / penyiapan workspace → shell.
- `ShellViewModel` memegang sidebar, top bar, drawer, dan palet perintah. Halaman di dalam shell adalah
  `PageViewModel` yang dibuat lewat DI (`PageCatalog`) dan dimuat oleh `NavigationService`
  (riwayat untuk tombol kembali, galat pemuatan yang diharapkan menjadi toast).
- `ViewLocator` memetakan `…ViewModels.X.FooViewModel` ke `…Views.X.FooView` sekali saat start.
- Item navigasi tanpa halaman (`PageType == null`) tampil nonaktif dengan tooltip "fase berikutnya".

### Dialog dan drawer

`DialogService.ShowAsync(DialogViewModel)` menampilkan modal di `MainWindow`; isi modal diambil dari
`ViewLocator` (mis. `AssetDialogView`). Dialog formulir tetap terbuka bila validasi gagal dan menampilkan
galatnya di banner. `DrawerService` menampilkan panel kanan (riwayat notifikasi).

### Pintasan

`Ctrl+K` membuka pencarian global; `Esc` menutup dialog, palet, atau drawer; `Enter` membuka hasil atau baris
tabel yang dipilih.

## Desain: dari Figma ke kode

| Sumber (Figma `bwELeYGiG9mQt9jCYYdia2`) | Berkas | Dihasilkan oleh |
|---|---|---|
| Variabel warna (gelap/terang), spasi, radius, stroke, ukuran, tipografi, elevasi | `design-system/tokens.json` → `Styles/Tokens.g.axaml`, `Styles/Typography.g.axaml` | `scripts/build_tokens.py` (juga memeriksa kontras WCAG AA) |
| Komponen `Icon/*` | `design-system/icons/*.svg` → `Styles/Icons.g.axaml` | `scripts/build_icons.py` |
| Logo resmi | `assets/brand/original` → `Assets/Brand/*.png` | `scripts/build_brand_assets.py` (tanpa mengubah bentuk atau tipografi) |

Kunci sumber daya: `Brush.<Grup>.<Nama>` / `Color.<Grup>.<Nama>` (per tema), `Space.*`, `Pad.*`, `Radius.*`,
`Size.*`, kelas teks `h1`, `h3`, `body`, `body-small`, `label`, `label-small`, `overline`, `metric`, `code`,
dan `Border.elevation-1..4`. `Theming/FluentBridge.cs` mengisi palet Fluent dan kunci kontrol bawaan
(TextBox, ComboBox, CheckBox, …) dari token yang sama, sehingga tidak ada warna yang ditulis dua kali.

### Pustaka komponen (`Controls/`, `Styles/Controls.axaml`)

| Komponen Figma | Implementasi |
|---|---|
| Button (Primary/Secondary/Ghost/Danger, Default/Hover/Focus/Active/Disabled) | `ControlTheme` Button + kelas `primary`, `ghost`, `danger`, `icon`, `link`, `chip` |
| Navigation item (Default/Hover/Focus/Active/Disabled/Planned) | `ControlTheme NavItem` + kelas `active` |
| Input, Select, Checkbox, Radio, Switch | Kontrol Fluent dengan token lewat `FluentBridge` + `FormField` (label, wajib, petunjuk, galat) |
| Severity badge, Validation status, AI hypothesis badge | `StatusBadge` (`Tone`: critical/high/medium/low/severity-info/info/success/warning/error/neutral/ai) |
| Notification | `NotificationBar` |
| Toast | `Border.toast` di `MainWindow` |
| Modal, Drawer, Command palette | `Border.modal`, `Border.drawer`, `SearchView` |
| Data table, Finding row, Pagination | `ListBox.table`, `Border.table-header`, kolom 96/*/88/112/184/268/56 |
| Chart / Severity bars | `ToneBar` |
| Kartu metrik | `MetricCard` |
| Keadaan kosong | `EmptyState` |
| Ikon | `Icon` (geometri 24×24, stroke 1.75, ujung bulat) |
| Logo | `BrandLogo` (varian gelap/terang mengikuti tema) |

Fokus keyboard memakai `:focus-visible` dengan `Border.Focus` 2 px, sama dengan status Focus di Figma.

## Fitur dan batasnya

| Fitur | Status |
|---|---|
| Splash, sambutan, pengenalan, penyiapan workspace | Berfungsi |
| Ikhtisar | Angka dari basis data; kartu "Prioritas teratas" menjelaskan bahwa skor belum dihitung |
| Proyek, aset, otorisasi, cakupan | Berfungsi; kemampuan asesmen per jenis aset ditampilkan dengan status importer "fase berikutnya" |
| Asesmen | Dibuat sebagai draf di bawah otorisasi yang mengizinkan domainnya; riwayat berupa linimasa |
| Temuan, detail temuan | Kueri, filter, halaman, provenance dari basis data. Kosong sampai importer tersedia |
| Bukti | Catatan dan lampiran analis, verifikasi hash. Bukti impor menunggu importer |
| Pencarian global | Proyek, aset, asesmen, temuan di workspace aktif |
| Preferensi, basis data lokal, cadangan, pemulihan, rantai audit | Berfungsi |
| Impor hasil, analisis AI, validasi, remediasi, laporan, ekspor SARIF | Belum dibangun; tombol dan navigasi nonaktif dengan penjelasan |
| Hapus permanen proyek arsip (zona berbahaya di Figma) | Tidak ditampilkan; akan dibangun bersama kebijakan retensi |

## Uji

| Proyek | Isi |
|---|---|
| `tests/CyberNalar.Tests` | Domain (aturan proyek, otorisasi, aset, cakupan, rantai audit, validasi), integrasi SQLite sungguhan (migrasi, persistensi setelah restart, atomisitas, audit dan deteksi perubahan, kueri temuan, bukti dan integritas berkas, cadangan dan pemulihan, preferensi), integrasi engine Python (dilewati bila engine tidak dikonfigurasi) |
| `tests/CyberNalar.Desktop.Tests` | Avalonia headless (Skia): alur pertama kali sampai proyek tersimpan dan dibuka ulang, navigasi ke setiap modul, pergantian tema, penanganan galat, pencarian, cadangan/pemulihan dari layar, fon, dan tangkapan layar 1280×800, 1440×900, 1920×1080 dalam dua tema |

Data temuan untuk uji kueri dan tangkapan layar disisipkan sebagai fixture di proyek uji karena importer belum
ada; aplikasi sendiri tidak pernah membuat temuan contoh. Gambar acuan Figma untuk perbandingan visual ada di
`tests/visual/figma-reference/`.
