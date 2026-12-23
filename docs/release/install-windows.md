# Memasang CyberNalar di Windows

**Persyaratan:** Windows 11 x64 (disarankan) atau Windows 10 x64 edisi yang masih didukung .NET 10. Tidak memerlukan hak administrator.

> **Penting:** installer CyberNalar 0.1.0-rc.2 **belum ditandatangani dengan sertifikat Authenticode**. Windows SmartScreen menampilkan "Windows protected your PC". Pada Windows 11 dengan **Smart App Control** aktif, berkas tidak bertanda tangan dapat diblokir sepenuhnya; dalam kasus itu installer ini tidak dapat dipakai. Pasang hanya bila Anda telah memverifikasi checksum.

## Memasang
1. Verifikasi berkas unduhan di PowerShell: `Get-FileHash .\CyberNalar-<versi>-win-x64-setup.exe -Algorithm SHA256`, lalu cocokkan dengan `SHA256SUMS.txt` dari halaman rilis.
2. Jalankan installer. Bila SmartScreen muncul, klik **More info** lalu **Run anyway** (hanya setelah checksum cocok).
3. Ikuti wizard. Pilihan "Create a desktop shortcut" aktif secara bawaan. Aplikasi dipasang untuk akun Anda di `%LOCALAPPDATA%\Programs\CyberNalar` dan muncul di Start Menu.

Pemasangan senyap (untuk administrator TI): `CyberNalar-<versi>-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /CURRENTUSER /TASKS=desktopicon`.

## Penggunaan pertama
Aplikasi menampilkan layar pembuka, lalu membantu membuat workspace. Data aplikasi, preferensi, log, dan laporan crash lokal ada di `%LOCALAPPDATA%\CyberNalar\`. Engine analisis (Python) sudah termasuk; tidak perlu memasang Python. Analisis AI memerlukan model lokal (misalnya Ollama) yang dipasang terpisah.

## Memperbarui
Jalankan installer versi baru; instalasi lama diganti dan data Anda tetap. Buat cadangan workspace dari aplikasi sebelum memperbarui.

## Menghapus
Settings > Apps > Installed apps > CyberNalar > Uninstall. Uninstaller menanyakan apakah data di `%LOCALAPPDATA%\CyberNalar` ikut dihapus (bawaan: **tidak**). Workspace di folder lain tidak disentuh. Uninstall senyap mempertahankan data kecuali diberi `/DELETEUSERDATA`.
