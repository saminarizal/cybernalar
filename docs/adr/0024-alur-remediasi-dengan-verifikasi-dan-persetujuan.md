# ADR-0024 — Alur remediasi: enam status, verifikasi berbukti, persetujuan analis

- **Status:** Accepted (2026-12-23).
- **Konteks:** Item remediasi sebelumnya hanya kolom status di `remediation_tasks`. Diperlukan penugasan, prioritas, tenggat, catatan dan progres, riwayat status, catatan audit, buka kembali, dan aturan bahwa temuan tidak boleh dinyatakan selesai tanpa bukti verifikasi dan persetujuan manusia.

## Keputusan

1. **Status:** `open` (Terbuka), `in_progress` (Dikerjakan), `pending_verification` (Menunggu verifikasi), `resolved` (Terselesaikan), `reopened` (Dibuka kembali), `accepted_risk` (Risiko diterima). Transisi manual diatur `RemediationWorkflow` (Domain); **`resolved` tidak pernah transisi manual**.
2. **Hanya temuan tervalidasi** (Terkonfirmasi, Risiko diterima, Perbaikan terverifikasi) yang dapat dikaitkan; hasil alat yang belum diputuskan analis tidak dapat diremediasi.
3. **Verifikasi:** dari `pending_verification`, analis memilih bukti setelah perbaikan untuk **setiap** temuan terkait dan menulis pernyataan (≥ 20 karakter). *Disetujui* → keputusan validasi `fixed_verified` per temuan (memakai bukti itu) lalu item `resolved` dengan progres 100. *Ditolak* → item kembali `in_progress`. Aturan diperiksa tiga kali: Domain, layanan, dan trigger SQLite (`trg_remediation_resolved_needs_approval`, `trg_remediation_evidence_matches`), sehingga penulisan langsung ke basis data pun ditolak.
4. **Risiko diterima** butuh pemilik risiko, tanggal tinjau ulang di masa depan, dan alasan ≥ 20 karakter; temuan terkait dicatat sebagai keputusan validasi `risk_accepted`.
5. **Buka kembali** dari `resolved` atau `accepted_risk` (alasan ≥ 20 karakter): progres kembali 0, temuan terkait kembali `confirmed` dengan bukti konfirmasi terakhir.
6. **Jejak:** `remediation_status_history`, `remediation_notes`, `remediation_verifications` (+ `remediation_verification_evidence`) append-only; setiap aksi menulis `audit_log` (`remediation.created`, `.updated`, `.findings_linked`, `.finding_unlinked`, `.status_changed`, `.reopened`, `.note_added`, `.verified`, `.verification_rejected`).

## Konsekuensi

- (+) Status "Terselesaikan" selalu didukung bukti per temuan dan keputusan manusia yang tercatat; papan remediasi dan laporan membaca data yang sama.
- (−) Aplikasi pengguna tunggal: pemisahan tugas (orang yang memperbaiki ≠ orang yang menyetujui) tidak dapat ditegakkan; yang ditegakkan adalah tindakan persetujuan eksplisit terpisah oleh analis yang tercatat.
- (−) Verifikasi lewat impor ulang hasil pemindaian (asesmen verifikasi otomatis) belum dibangun; bukti uji ulang dimasukkan sebagai catatan atau berkas bukti.
