# Laporan: Mesin Asesmen Keamanan CyberNalar

> Branch `feat/security-engine` (dibuat dari `feat/avalonia-desktop`, PR #3 belum digabung) · 2026-12-20
> Rincian teknis: [docs/14](14-integrasi-alat-keamanan.md) · keputusan: [ADR-0019](adr/0019-mesin-asesmen-adaptor-impor.md)

## Ringkasan

Mesin asesmen dibangun sebagai **arsitektur adaptor impor**: CyberNalar membaca laporan JSON/SARIF yang dihasilkan
analis dengan alatnya sendiri, memvalidasi masukan, menormalisasi, mengkorelasikan duplikat lintas alat,
menyimpan bukti mentah secara append-only, dan memberi analis alur validasi dengan justifikasi dan jejak audit.
Sesuai ADR-0002, **aplikasi tidak menjalankan pemindaian**; deteksi alat hanya memeriksa keberadaan berkas dan,
bila diminta, menjalankan `--version`.

## Yang dikerjakan

| Area | Isi | Lokasi |
|---|---|---|
| Evaluasi alat | Semgrep CE/Opengrep, Bandit, ZAP, Trivy, OSV-Scanner: kemampuan, format, lisensi, platform; diverifikasi ke sumber resmi 2026-12-20 | docs/14 §1 |
| Fixture nyata | Proyek uji rentan `tests/sample-apps/vuln-python`; laporan asli dari Bandit 1.9.4, Semgrep 1.190.0 (lokal), Trivy, OSV-Scanner v2.8.0, ZAP 2.17.1 (CI, digest dipin) dengan manifest versi/perintah/sha256 | `engines/security/tests/fixtures`, `scripts/fixtures`, workflow `generate-fixtures` |
| Adaptor importer (Python) | SARIF generik + profil per alat (L1/L2), format asli Semgrep/Bandit/Trivy/OSV/ZAP JSON (L3); batas ukuran/kedalaman, pembatalan, penyamaran rahasia | `engines/security/app/importers` |
| Normalisasi & korelasi | Kunci per jenis temuan: kode, konfigurasi, dependensi (nama PEP 503 + ID kerentanan kanonik), web (origin + plugin) | `importers/correlate.py` |
| Job API | `POST /v1/jobs` idempoten, status, batal, SSE, batas waktu; workspace terkunci (tolak path absolut, `..`, symlink keluar) | `app/api/v1`, `app/jobs` |
| Kontrak IPC 1.1 | Aditif terhadap 1.0; format, field ternormalisasi, `/v1/workspace`, `/v1/tools`, kode masalah baru | `contracts/ipc/v1` |
| Skema DB 0002 | Status sumber impor, tingkat dukungan, metadata hasil mentah, aset pada temuan, status validasi Ditinjau/Duplikat, pemilik keputusan risiko | `db/migrations/0002_…sql` |
| .NET Domain/Application | `ValidationPolicy`, evaluasi cakupan, `ImportPlanner`, `ImportService`, `ValidationService` | `src/CyberNalar.Domain`, `src/CyberNalar.Application` |
| Infrastruktur | Repositori impor/validasi, kueri temuan (filter, urut, kelompok, riwayat, kandidat duplikat), runner migrasi dengan `foreign_keys=off` | `src/CyberNalar.Infrastructure` |
| UI (Avalonia) | Layar impor (Figma 10/11), daftar temuan dengan filter/urut/kelompok, detail dengan hasil mentah per alat, tab Validasi/Riwayat, riwayat impor per asesmen | `src/CyberNalar.Desktop` |

## Status validasi

Pemetaan permintaan ke status yang ada: Unreviewed → *Belum ditinjau*, Under Review → *Sedang ditinjau*,
Confirmed → *Terkonfirmasi*, False Positive → *Positif palsu*, Duplicate → *Duplikat* (wajib menunjuk temuan utama
dalam proyek yang sama), Requires Investigation → *Perlu investigasi*, Accepted Risk → *Risiko diterima*
(wajib pemilik keputusan). Keputusan penting (Terkonfirmasi, Positif palsu, Duplikat, Risiko diterima, Tidak berlaku, Perbaikan
terverifikasi) butuh justifikasi minimal 20 karakter; Terkonfirmasi dan Perbaikan terverifikasi butuh bukti. Setiap keputusan masuk log audit
berantai hash. Hasil alat dan keputusan analis tampil terpisah ("Hasil mentah alat" vs tab "Validasi").

## Pengujian

| Lapisan | Jumlah | Catatan |
|---|---|---|
| Engine Python (pytest) | 95 lulus | Lokal dan CI Ubuntu/Windows/macOS; termasuk validasi hasil terhadap skema IPC |
| .NET (xunit v3) | 98 per OS | CI Ubuntu/Windows/macOS; termasuk 10 uji pipeline impor dengan keluaran engine terekam dari laporan nyata |
| Uji lintas proses | 1 (termasuk dalam 98) | `RealEngineImportTests`: ImportService → engine Python sungguhan → SQLite; lulus di CI ketiga OS |
| Skema DB | `tools/db/test_schema.py` | Migrasi 0002 di atas data 0001, trigger, view |
| UI headless (Avalonia) | 14 per OS | Termasuk tangkapan layar 1440×900 terang/gelap layar impor |

Angka di atas adalah hitungan tes, bukan metrik riset. Tidak ada angka akurasi deteksi yang diklaim.

## Batasan

Lihat docs/14 §6. Pokoknya: tanpa orkestrasi pemindaian; ZAP XML, Gitleaks, Burp, Nessus, CycloneDX/VEX belum
didukung; fingerprint kode bergantung nomor baris; skor prioritas dan pelacak remediasi belum ada (ditampilkan
"belum dihitung"); seret-dan-lepas belum ada; manifest fixture Trivy mencatat versi `dev` (fixture dibuat sebelum
ldflags versi ditambahkan); dukungan Windows/macOS hanya teruji di runner CI, belum diuji manual.
