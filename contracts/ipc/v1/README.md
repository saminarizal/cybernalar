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

Hasil per jenis job: `import.parse` → `importParseResult`, `ai.analyze` → `aiAnalyzeResult`, `ai.narrate` → `aiNarrateResult`, `kb.index` → `{indexed, skipped}` (skema menyusul di 1.1). Error: `problem` (RFC 9457).

Aturan yang tidak dapat diungkapkan di JSON Schema dan ditegakkan di kode kedua sisi:
- token dibandingkan dengan waktu konstan; header `Host` harus `127.0.0.1:<port>`;
- path diselesaikan terhadap akar workspace dan ditolak bila keluar akar setelah resolusi symlink;
- hash berkas diverifikasi sebelum parsing;
- header `X-CN-Provider-Credential` tidak dicatat, tidak disimpan, dan dibuang setelah panggilan;
- engine tidak membuka koneksi ke host selain `provider.base_url` dari permintaan narasi.

Uji: `python contracts/ipc/v1/test_contracts.py`.
