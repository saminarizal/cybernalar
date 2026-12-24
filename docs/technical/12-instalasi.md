# 12 — Installation Guide

> Panduan pengguna rinci: [docs/release/install-windows.md](../release/install-windows.md), [install-macos.md](../release/install-macos.md), [verify.md](../release/verify.md) · Manual pengguna §5

## 1. Platform
| Platform | Paket 0.2.0 | Status pengujian |
|---|---|---|
| Windows x64 | `CyberNalar-0.2.0-win-x64-setup.exe` (80,9 MB) | Uji otomatis di Windows Server 2025 (`windows-2025`). Windows 10 dan 11 belum diuji (AUD-02) |
| macOS Apple Silicon | `CyberNalar-0.2.0-macos-arm64.dmg` (102,3 MB) | Uji otomatis di `macos-15` arm64. macOS 26 dan Mac Intel belum diuji atau didukung |
| Linux | Tidak ada paket | Build dan uji di CI saja |

Paket belum bertanda tangan kode (AUD-01). Selalu periksa checksum sebelum memasang.

## 2. Memasang paket rilis
1. Unduh dari github.com/saminarizal/cybernalar/releases/tag/v0.2.0 beserta `SHA256SUMS.txt`.
2. Periksa checksum:
   - Windows: `Get-FileHash .\CyberNalar-0.2.0-win-x64-setup.exe -Algorithm SHA256`
   - macOS: `shasum -a 256 CyberNalar-0.2.0-macos-arm64.dmg`
3. Opsional: periksa atestasi provenance dengan `gh attestation verify <berkas> --repo saminarizal/cybernalar` (log transparansi Sigstore index 4576357182).
4. Pasang:
   - Windows: jalankan installer; di SmartScreen pilih **More info** > **Run anyway**. Pemasangan senyap: `/VERYSILENT /SUPPRESSMSGBOXES /CURRENTUSER /TASKS=desktopicon`.
   - macOS: seret ke Applications, buka sekali, lalu izinkan di **System Settings > Privacy & Security > Open Anyway**.
5. Opsional, untuk analisis AI: pasang Ollama, lalu jalankan `ollama pull qwen3:4b` dan `ollama pull nomic-embed-text`.

## 3. Lokasi data
| Data | Windows | macOS |
|---|---|---|
| Aplikasi | `%LOCALAPPDATA%\Programs\CyberNalar` | `/Applications/CyberNalar.app` |
| Data aplikasi, log, laporan crash | `%LOCALAPPDATA%\CyberNalar\` | `~/Library/Application Support/CyberNalar/` |
| Workspace | Folder bawaan di atas atau folder pilihan pengguna | Sama |

Laporan crash hanya lokal (`<data>/logs/crash/`, maksimal 20 berkas, path disamarkan), tanpa pengiriman otomatis.

## 4. Memperbarui dan menghapus
- **Memperbarui:** buat cadangan workspace, lalu pasang versi baru. Migrasi basis data berjalan otomatis saat workspace dibuka, setelah cadangan pra-migrasi dibuat.
- **Menghapus di Windows:** lewat Installed apps. Data tidak ikut dihapus kecuali dipilih. Uninstall senyap mempertahankan data kecuali diberi `/DELETEUSERDATA`.
- **Menghapus di macOS:** seret aplikasi ke Trash. Data di `~/Library/Application Support/CyberNalar/` dihapus manual bila diinginkan.

## 5. Build dari kode sumber
Kebutuhan: .NET SDK 10.0.100 atau lebih baru (`global.json`, `rollForward: latestFeature`), Python 3.12, dan [uv](https://docs.astral.sh/uv/). Akses ke api.nuget.org dan PyPI diperlukan saat restore.

```bash
git clone https://github.com/saminarizal/cybernalar.git
cd cybernalar
dotnet build CyberNalar.slnx
cd engines/security && uv sync --locked && cd ../..

# Arahkan aplikasi ke engine dari source
# Windows PowerShell:
#   $env:CYBERNALAR_ENGINE_PYTHON = "$PWD\engines\security\.venv\Scripts\python.exe"
#   $env:CYBERNALAR_ENGINE_DIR    = "$PWD\engines\security"
# macOS / Linux:
export CYBERNALAR_ENGINE_PYTHON="$PWD/engines/security/.venv/bin/python"
export CYBERNALAR_ENGINE_DIR="$PWD/engines/security"

dotnet run --project src/CyberNalar.Desktop
```

Opsi peluncuran:

- `--data-root <folder>`: memakai folder data lain.
- `--smoke-test`: keluar setelah layar pertama tampil.
- `--check-engine`: menjalankan engine, memeriksa kesehatannya, lalu keluar.

Konfigurasi juga dibaca dari `appsettings.json` dan variabel lingkungan berawalan `CYBERNALAR_`. Tanpa variabel engine, aplikasi yang dijalankan dari source menampilkan status engine "not configured". Aplikasi tidak memakai engine palsu.

## 6. Membuat paket rilis
Paket dibuat oleh workflow `release`, bukan secara lokal. Rinciannya: `dotnet publish --self-contained` per RID, engine dibundel dengan CPython 3.12.13 dan dependensi ber-hash, THIRD-PARTY-NOTICES dan SBOM, Inno Setup atau DMG, checksum, atestasi, lalu draft rilis bila `draft_release=true`. Lihat [docs/release/README.md](../release/README.md) dan [14](14-pemeliharaan.md) §5.
