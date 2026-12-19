<p align="center">
  <img src="assets/brand/derived/logo-horizontal-light.png" alt="CyberNalar — Keamanan Siber yang Bernalar" width="520">
</p>

**CyberNalar** adalah aplikasi desktop *AI-Assisted Application Security Assessment* untuk Windows 10/11 x64 dan macOS 14+ (Apple Silicon).
CyberNalar membantu analis mengimpor hasil pemindaian yang sah, mengorelasikan bukti, mengajukan
hipotesis AI yang dapat dijelaskan (SHAP/LIME, model XAI-VD), dan menyerahkan keputusan akhir kepada manusia.

> **Status: Phase 1 (fondasi).** Aplikasi dan engine lokal sudah berjalan, tetapi modul analisis
> (impor, korelasi, pengayaan, hipotesis AI, validasi, laporan) **belum dibangun**. Aplikasi menampilkannya
> sebagai "Direncanakan". Belum ada rilis.

## Prinsip
Berbasis bukti · validasi manusia · AI yang dapat dijelaskan · modular · local-first dan privacy-first ·
hanya penilaian yang diotorisasi (CyberNalar tidak memindai target) · riset yang dapat direproduksi ·
temuan terverifikasi dipisahkan dari hipotesis AI · tidak ada hasil atau metrik palsu.

## Struktur
| Folder | Isi |
|---|---|
| `desktop/` | Solution .NET 11: Domain, Application, Infrastructure, Shared, aplikasi MAUI Blazor Hybrid, tes |
| `ai-engine/` | AI Engine Python 3.12 (FastAPI, lokal) |
| `design-system/` | Design token (sumber tunggal warna UI) |
| `assets/brand/` | Logo resmi (`original/`, tidak diubah) dan turunannya (`derived/`) |
| `scripts/` | Pembangun token dan aset merek |
| `docs/` | Perencanaan Phase 0, ADR, dan laporan per fase |

## Pengembangan
Kebutuhan: .NET SDK 11.0.100+ dengan workload MAUI, Python 3.12, [uv](https://docs.astral.sh/uv/).

```bash
cd ai-engine && uv sync --locked && uv run pytest
dotnet test desktop/CyberNalar.Tests/CyberNalar.Tests.csproj
dotnet build desktop/CyberNalar.Desktop/CyberNalar.Desktop.csproj -f net11.0-windows10.0.19041.0
```
Agar aplikasi dapat menjalankan engine dari source, set `CYBERNALAR_ENGINE_PYTHON` dan `CYBERNALAR_ENGINE_DIR`
(lihat [ai-engine/README.md](ai-engine/README.md)).

## Lisensi
Kode: [Apache-2.0](LICENSE). Nama dan logo CyberNalar mengidentifikasi proyek ini dan tidak termasuk hak merek (lihat [NOTICE](NOTICE)).

Bagian dari tesis XAI-VD — Samin Arizal, Magister Teknologi Informasi, Universitas Bina Sarana Informatika.
