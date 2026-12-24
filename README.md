<p align="center">
  <img src="assets/brand/derived/logo-horizontal-light.png" alt="CyberNalar — Keamanan Siber yang Bernalar" width="520">
</p>

**CyberNalar** adalah aplikasi desktop *AI-Assisted Application Security Assessment* yang dibangun dengan
Avalonia UI dan .NET 10. CyberNalar membantu analis mengelola proyek asesmen yang diizinkan, mencatat aset dan
cakupannya, mengimpor hasil pemindaian yang sah, mengorelasikan bukti, mengajukan hipotesis AI yang dapat
dijelaskan (SHAP/LIME, model XAI-VD), dan menyerahkan keputusan akhir kepada manusia.

> **Status: kandidat rilis 0.1.0-rc.2 (pra-rilis).** Antarmuka aplikasi dan laporan berbahasa Inggris. Workspace, proyek, otorisasi, cakupan, impor hasil alat,
> bukti, analisis AI lokal dengan RAG, validasi manusia, prioritas, remediasi, dan laporan sudah berfungsi.
> Evaluasi QA memutuskan aplikasi **belum siap untuk produksi** (6 cacat Mayor terbuka,
> [docs/qa](docs/qa/README.md)). Paket Windows dan macOS dibangun dan diuji otomatis di CI tetapi belum
> ditandatangani dan belum diuji manual di perangkat pengguna. Rilis dan instalasi: [docs/release](docs/release/README.md).
>
> **Sedang dikerjakan (branch `feat/importers-0.2`, belum dirilis):** importer untuk 21 alat keamanan, termasuk SCA, IaC, DAST, SBOM/VEX, dan keamanan AI/LLM. Daftar dan status: [docs/18](docs/18-rencana-importer-0.2.0.md).

## Prinsip
Berbasis bukti · validasi manusia · AI yang dapat dijelaskan · modular · local-first dan privacy-first ·
hanya penilaian yang diotorisasi (CyberNalar tidak memindai target) · riset yang dapat direproduksi ·
temuan terverifikasi dipisahkan dari hipotesis AI · tidak ada hasil atau metrik palsu.

## Struktur
| Folder | Isi |
|---|---|
| `src/CyberNalar.Domain` | Entitas dan aturan: proyek, otorisasi, aset, kemampuan asesmen per jenis aset, cakupan, rantai audit. Tanpa dependensi. |
| `src/CyberNalar.Application` | Use case dan port (repositori, workspace, pemeliharaan basis data, penyimpanan berkas). |
| `src/CyberNalar.Infrastructure` | SQLite (ADO.NET, migrasi tertanam), log audit berantai hash, penyimpanan beralamat hash, cadangan AES-256-GCM, host engine. |
| `src/CyberNalar.Desktop` | Aplikasi Avalonia (MVVM, CommunityToolkit.Mvvm, DI, Serilog): shell, layar, pustaka komponen, token tema. |
| `engines/security` | Engine lokal Python 3.12 (FastAPI, hanya `127.0.0.1`, token sesi). |
| `engines/ai`, `engines/risk` | Penanda modul: AI direncanakan; risiko diimplementasikan di .NET (ADR-0018). |
| `tests/` | `CyberNalar.Tests` (unit + integrasi SQLite sungguhan), `CyberNalar.Desktop.Tests` (UI headless + tangkapan layar), `visual/figma-reference` |
| `db/migrations` | Skema SQLite (sumber tunggal, disematkan ke Infrastructure) |
| `contracts/ipc/v1` | Kontrak IPC desktop ↔ engine |
| `design-system/` | Token desain dari variabel Figma dan ikon SVG |
| `assets/brand/` | Logo resmi (`original/`, tidak diubah) dan turunannya (`derived/`) |
| `scripts/` | Generator token, ikon, dan aset merek |
| `docs/` | Perencanaan, arsitektur, ADR, laporan per fase, QA (`docs/qa`), rilis (`docs/release`) |
| `installer/`, `tools/release/` | Installer Windows (Inno Setup), bundle dan DMG macOS, bundel engine, notices/SBOM, manifest rilis |
| `website/` | Website resmi statis (`python website/build.py`) |

## Pengembangan lokal
Kebutuhan: .NET SDK 10.0.100+ (lihat `global.json`), Python 3.12, [uv](https://docs.astral.sh/uv/).

```bash
dotnet build CyberNalar.slnx
dotnet run --project src/CyberNalar.Desktop                 # jalankan aplikasi
dotnet test tests/CyberNalar.Tests                          # unit + integrasi (SQLite sungguhan)
dotnet test tests/CyberNalar.Desktop.Tests                  # UI headless; PNG di bin/.../screenshots
cd engines/security && uv sync --locked && uv run pytest    # engine lokal
```

Opsi peluncuran: `--data-root <folder>` memakai folder data lain (mis. untuk uji), `--smoke-test` keluar
setelah layar pertama tampil, `--check-engine` menjalankan engine lokal, memeriksa kesehatannya, lalu keluar. Konfigurasi juga dibaca dari `appsettings.json` dan variabel lingkungan
berawalan `CYBERNALAR_` (mis. `CYBERNALAR_DATA_ROOT`). Agar aplikasi menjalankan engine dari source, set
`CYBERNALAR_ENGINE_PYTHON` dan `CYBERNALAR_ENGINE_DIR` (lihat [engines/security/README.md](engines/security/README.md)).

Mengubah desain: perbarui `design-system/tokens.json` atau `design-system/icons/*.svg` dari Figma, lalu
jalankan `python scripts/build_tokens.py` dan `python scripts/build_icons.py`. CI memeriksa keduanya sinkron.

Data lokal ada di `%LOCALAPPDATA%/CyberNalar` (Windows), `~/Library/Application Support/CyberNalar` (macOS),
atau `~/.local/share/CyberNalar` (Linux): `config/preferences.json`, `logs/*.clef` (log terstruktur), dan
folder workspace (`workspace.db`, `files/`, `backups/`). Penjelasan kode ada di
[docs/architecture/desktop-code.md](docs/architecture/desktop-code.md).

## Lisensi
Kode: [Apache-2.0](LICENSE). Nama dan logo CyberNalar mengidentifikasi proyek ini dan tidak termasuk hak merek (lihat [NOTICE](NOTICE)).

Bagian dari tesis XAI-VD — Samin Arizal, Magister Teknologi Informasi, Universitas Bina Sarana Informatika.
