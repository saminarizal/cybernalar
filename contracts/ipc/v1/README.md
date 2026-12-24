# Kontrak IPC v1 (.NET ↔ engine Python)

Sumber kebenaran: `ipc-v1.schema.json` (JSON Schema 2020-12). Keputusan: ADR-0010 dan ADR-0016.

| Metode | Path | Body / jawaban (`$defs`) |
| --- | --- | --- |
| stdout baris 1 | — | `handshake` |
| GET | `/v1/health` | `{status, version, contract_versions}` |
| POST | `/v1/jobs` | `jobRequest` → `jobStatus` (202) |
| GET | `/v1/jobs/{job_id}` | `jobStatus` |
| GET | `/v1/jobs/{job_id}/events` | SSE, setiap event satu `jobStatus` |
| POST | `/v1/jobs/{job_id}/cancel` | `jobStatus` |
| PUT | `/v1/workspace` (1.1) | `workspaceRequest` → `{configured}` |
| DELETE | `/v1/workspace` (1.1) | `{configured: false}` |
| GET | `/v1/tools[?probe_versions=true]` (1.1) | `toolInventory` |

Hasil per jenis job: `import.parse` → `importParseResult`, `ai.analyze` → `aiAnalyzeResult`, `ai.narrate` → `aiNarrateResult`, `kb.index` → `{indexed, skipped}` (skema menyusul di 1.1). Error: `problem` (RFC 9457).

Aturan yang tidak dapat diungkapkan di JSON Schema dan ditegakkan di kode kedua sisi:
- token dibandingkan dengan waktu konstan; header `Host` harus `127.0.0.1:<port>`;
- path diselesaikan terhadap akar workspace dan ditolak bila keluar akar setelah resolusi symlink;
- hash berkas diverifikasi sebelum parsing;
- header `X-CN-Provider-Credential` tidak dicatat, tidak disimpan, dan dibuang setelah panggilan;
- engine tidak membuka koneksi ke host selain `provider.base_url` dari permintaan narasi.

Versi 1.1 (aditif, 2026-12-20): format `semgrep-json` dan `bandit-json`; field normalisasi pada `rawResult` dan `candidateFinding` (paket, web, keyakinan alat, status alat); `path_bases`; aturan korelasi `package_vuln` dan `alert_instance`; kode problem `not_implemented`, `workspace_not_set`, `conflict`, `not_found`. Engine 0.2.0 melayani 1.0 dan 1.1 (`contract_versions` pada handshake). Hanya `import.parse` yang diimplementasikan; jenis job lain dijawab 501 `not_implemented`.

Versi 1.3 (aditif, 2026-12-24): format impor alat 0.2.0 (`gitleaks-json`, `grype-json`, `pip-audit-json`, `npm-audit-json`, `kics-json`, `hadolint-json`, `modelscan-json`, `modelaudit-json`, `nuclei-jsonl`, `promptfoo-json`, `cyclonedx-json`, `garak-hitlog`, `burp-xml`, `nessus-xml`, `openvas-xml`) pada `expected_format` dan `detected_format`; kategori alat `ai_ml`; berkas laporan JSON Lines dan XML (diparse aman, lihat docs/18). Format baru hanya dapat dipaksa lewat `expected_format` dengan kontrak 1.3; dengan `auto`, engine dapat melaporkan `detected_format` baru kepada klien versi lebih lama. Engine melayani 1.0 sampai 1.3.

Uji: `python contracts/ipc/v1/test_contracts.py`. Keluaran importer nyata juga divalidasi terhadap skema ini di `engines/security/tests/test_jobs_api.py`.
