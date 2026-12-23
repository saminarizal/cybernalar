# Verifying release files

The CyberNalar packages are not signed with a publisher certificate, so checksum verification is the main way to make sure the file you downloaded is exactly the one CI built.

## 1. SHA-256 checksum
Download `SHA256SUMS.txt` from the same GitHub release page as the package.

- **Windows (PowerShell):** `Get-FileHash .\CyberNalar-<version>-win-x64-setup.exe -Algorithm SHA256`
- **macOS / Linux:** `shasum -a 256 -c SHA256SUMS.txt --ignore-missing`

The value must match that file's line in `SHA256SUMS.txt` exactly. If it differs, do not install the file.

The checksums published on the CyberNalar website are taken from the release manifest that CI produces (`release-manifest.json`), not typed by hand.

## 2. Build provenance (GitHub attestation)
Releases created through the `release` workflow with `draft_release` have a provenance attestation (Sigstore) for every file in `SHA256SUMS.txt`. With the GitHub CLI:

```
gh attestation verify CyberNalar-<version>-win-x64-setup.exe --repo saminarizal/cybernalar
```

The attestation proves the file was built by this repository's workflow from the recorded commit. An attestation is **not** an OS code signature: Windows and macOS still warn when the file is opened.

## 3. Package contents
- `THIRD-PARTY-NOTICES.txt` in the app folder lists every third-party component with its license.
- `*.cdx.json` (CycloneDX SBOM) lists the same components per package.
- `*-engine-manifest.json` lists the Python version, the engine wheel hash, the requirements file hash, and the installed Python packages. Python dependencies are installed at build time with `--require-hashes` from `engines/security/uv.lock`.
