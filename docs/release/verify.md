# Memverifikasi berkas rilis

Paket CyberNalar belum ditandatangani dengan sertifikat penerbit, jadi verifikasi checksum adalah cara utama memastikan berkas yang Anda unduh sama persis dengan yang dibangun CI.

## 1. Checksum SHA-256
Unduh `SHA256SUMS.txt` dari halaman rilis GitHub yang sama dengan paketnya.

- **Windows (PowerShell):** `Get-FileHash .\CyberNalar-<versi>-win-x64-setup.exe -Algorithm SHA256`
- **macOS / Linux:** `shasum -a 256 -c SHA256SUMS.txt --ignore-missing`

Nilai harus sama persis dengan baris berkas tersebut di `SHA256SUMS.txt`. Bila berbeda, jangan pasang berkas itu.

Checksum yang diterbitkan di website CyberNalar diambil dari manifest rilis yang dibuat CI (`release-manifest.json`), bukan diketik manual.

## 2. Provenance build (atestasi GitHub)
Rilis yang dibuat lewat workflow `release` dengan `draft_release` memiliki atestasi provenance (Sigstore) untuk setiap berkas di `SHA256SUMS.txt`. Dengan GitHub CLI:

```
gh attestation verify CyberNalar-<versi>-win-x64-setup.exe --repo saminarizal/cybernalar
```

Atestasi membuktikan berkas dibangun oleh workflow repo ini dari commit yang tercatat. Atestasi **bukan** tanda tangan kode OS: Windows dan macOS tetap memperingatkan saat berkas dibuka.

## 3. Isi paket
- `THIRD-PARTY-NOTICES.txt` di folder aplikasi mencantumkan setiap komponen pihak ketiga beserta lisensinya.
- `*.cdx.json` (SBOM CycloneDX) mencantumkan komponen yang sama per paket.
- `*-engine-manifest.json` mencantumkan versi Python, hash wheel engine, hash berkas requirements, dan paket Python yang terpasang. Dependensi Python dipasang saat build dengan `--require-hashes` dari `engines/security/uv.lock`.
