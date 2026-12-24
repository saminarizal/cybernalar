# 06 — API and IPC Documentation

> Kontrak: IPC v1, versi 1.3 · Sumber kebenaran: [contracts/ipc/v1/ipc-v1.schema.json](../../contracts/ipc/v1/ipc-v1.schema.json) (JSON Schema 2020-12) · Keputusan: ADR-0010, ADR-0016 · Engine 0.4.0 melayani kontrak 1.0–1.3

## 1. Sifat API
API engine bersifat **internal**: hanya untuk aplikasi desktop CyberNalar di perangkat yang sama, bukan API publik. API mendengarkan di `127.0.0.1` pada port dinamis dan setiap permintaan wajib membawa token sesi. Klien lain tidak didukung.

## 2. Handshake
Baris pertama stdout engine:
```json
{"cybernalar_engine":"ready","port":53127,"token":"<256-bit>","version":"0.4.0","api":"v1","contract_versions":["1.0","1.1","1.2","1.3"]}
```
Port, token, dan versi pada contoh hanya ilustrasi. Desktop memakai `Authorization: Bearer <token>` dan `Host: 127.0.0.1:<port>` untuk setiap permintaan.

## 3. Endpoint
| Metode | Path | Kontrak | Body → jawaban (`$defs`) |
|---|---|---|---|
| GET | `/v1/health` | 1.0 | → `{status, version, contract_versions}` |
| GET | `/v1/capabilities` | 1.0 | → daftar kemampuan dan statusnya |
| GET | `/v1/system/hardware` | 1.0 | → informasi CPU, memori, GPU |
| GET | `/v1/system/process` | 1.0 | → statistik proses engine |
| POST | `/v1/system/shutdown` | 1.0 | → 202 |
| PUT | `/v1/workspace` | 1.1 | `workspaceRequest` → `{configured}` |
| GET | `/v1/workspace` | 1.1 | → status workspace engine |
| DELETE | `/v1/workspace` | 1.1 | → `{configured: false}` |
| GET | `/v1/tools[?probe_versions=true]` | 1.1 | → `toolInventory` (katalog alat dan versi terpasang; tidak menjalankan pemindaian) |
| POST | `/v1/jobs` | 1.0 | `jobRequest` → `jobStatus` (202) |
| GET | `/v1/jobs/{job_id}` | 1.0 | → `jobStatus` |
| GET | `/v1/jobs/{job_id}/events` | 1.0 | → Server-Sent Events, setiap event satu `jobStatus` |
| POST | `/v1/jobs/{job_id}/cancel` | 1.0 | → `jobStatus` |
| POST | `/v1/ai/providers/test` | 1.2 | `providerSpec` → latensi dan ketersediaan model |
| POST | `/v1/ai/providers/models` | 1.2 | `providerSpec` → daftar model |
| GET | `/v1/kb` | 1.2 | → katalog sumber basis pengetahuan |
| POST | `/v1/kb/search` | 1.2 | kueri → rujukan berperingkat |
| POST | `/v1/prioritize` | 1.2 | temuan dan kriteria → `prioritizationResult` |

## 4. Model job
`jobRequest = {contract, job_id, kind, payload}`. `job_id` dibuat oleh .NET dan berfungsi sebagai idempotency key.

| `kind` | Payload | Hasil | Status |
|---|---|---|---|
| `import.parse` | `importParseRequest` (path relatif workspace, SHA-256, format atau `auto`, `path_bases`) | `importParseResult` (`rawResult[]`, `candidateFinding[]`, format terdeteksi, tingkat dukungan) | Diimplementasikan |
| `ai.finding_analysis` | `aiFindingAnalysisRequest` (`findingInput`, penyedia, opsi KB, profil redaksi) | `aiAnalysisRecord` | Diimplementasikan (1.2) |
| `ai.correlation_review` | dua temuan | hubungan temuan beserta dasar bukti | Diimplementasikan (1.2) |
| `ai.assessment_summary` | temuan asesmen | ringkasan terverifikasi dan hipotesis | Diimplementasikan (1.2) |
| `kb.ingest`, `kb.index` | berkas sumber dan snapshot | jumlah dokumen dan chunk | Diimplementasikan (1.2) |
| `ai.analyze` | `aiAnalyzeRequest` | `aiAnalyzeResult` | Dicadangkan untuk klasifikator XAI-VD; belum diimplementasikan |
| `ai.narrate` | `aiNarrateRequest` | — | Digantikan; dijawab 501 |

Status job: `queued`, `running`, `succeeded`, `failed`, `cancelled`. Kemajuan dan log dikirim lewat SSE.

## 5. Galat
Semua galat berbentuk `problem` (RFC 9457): `type`, `title`, `status`, `detail`, `code`, dan `retriable`. Kode yang didefinisikan skema: `unauthorized`, `bad_host`, `contract_unsupported`, `validation_failed`, `path_outside_workspace`, `hash_mismatch`, `too_large`, `unsupported_format`, `schema_invalid`, `model_unavailable`, `model_checksum_mismatch`, `consent_required`, `provider_unreachable`, `timeout`, `cancelled`, `internal`, `not_implemented`, `workspace_not_set`, `conflict`, `not_found`. Keluaran model yang tetap tidak valid setelah satu perbaikan dicatat pada analisis sebagai `model_output_invalid` (status `failed`), bukan sebagai kode problem HTTP. Sejak 0.2.0, `retriable` bernilai `true` untuk gangguan koneksi, HTTP 429, dan 5xx, serta `false` untuk 401, 403, dan 404 (DEF-QA-01).

## 6. Aturan yang ditegakkan di kode
Aturan berikut tidak dapat dinyatakan dalam JSON Schema:

- Token dibandingkan dengan waktu konstan. Header `Host` harus persis `127.0.0.1:<port>` sebagai mitigasi DNS rebinding.
- Path diselesaikan terhadap akar workspace dan ditolak bila keluar dari akar setelah resolusi symlink.
- Hash berkas diverifikasi sebelum parsing.
- Header `X-CN-Provider-Credential` tidak dicatat, tidak disimpan, dan dibuang setelah panggilan.
- Engine hanya menghubungi `base_url` penyedia dari permintaan, dengan `trust_env=False`, tanpa mengikuti redirect, dan dengan batas respons 2 MiB.

## 7. Versi kontrak
| Versi | Tanggal | Perubahan (aditif) |
|---|---|---|
| 1.0 | 19–20 Des 2026 | Handshake, health, job `import.parse` (SARIF, Trivy, OSV, ZAP) |
| 1.1 | 20 Des 2026 | Semgrep, Bandit; field normalisasi; workspace; katalog alat |
| 1.2 | 20–23 Des 2026 | Job AI dan KB, endpoint penyedia, KB, dan prioritas; kode `consent_required` |
| 1.3 | 24 Des 2026 | 15 format impor 0.2.0; kategori alat `ai_ml`; JSON Lines dan XML |

Format baru hanya dapat dipaksa lewat `expected_format` dengan kontrak 1.3. Dengan `auto`, engine dapat melaporkan `detected_format` baru kepada klien versi lama.

## 8. Pengujian kontrak
- `python contracts/ipc/v1/test_contracts.py`: contoh valid lulus dan contoh tidak valid ditolak.
- `engines/security/tests/test_jobs_api.py`: keluaran importer nyata divalidasi terhadap skema.
- `scripts/sync_formats.py --check` (CI): daftar format sama di registri engine, skema, migrasi, katalog .NET, dan katalog alat.
- `ImportFormatCatalogTests` (.NET): katalog format desktop sama dengan skema.
