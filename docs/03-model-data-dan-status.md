# 03 — Model Data dan Taksonomi Status

> Status: Draft Phase 0 · inti dari prinsip 9 (pisahkan fakta dan hipotesis)

## 1. Entitas utama
| Entitas | Atribut penting |
|---|---|
| **Engagement** (Penugasan) | id, nama, pemilik aplikasi, cakupan (repo/host/URL), **catatan otorisasi** (pemberi izin, referensi dokumen, tanggal berlaku/berakhir), status |
| **ImportBatch** | id, engagement_id, nama berkas, SHA-256, ukuran, format terdeteksi, alat + versi alat, waktu impor, pengimpor |
| **Finding** | id, batch_id, rule_id, judul, CWE[], lokasi (file, baris, URL, paket@versi), severity alat, pesan, fingerprint, snippet (opsional, lokal) |
| **Cluster** | id, finding_id[], alasan korelasi (aturan mana yang cocok) |
| **Evidence** | id, target (finding/cluster), jenis (lokasi kode, request/response, data intel, catatan analis, lampiran), sumber, hash, waktu |
| **Enrichment** | finding_id, sumber (KEV/EPSS/CWE/OSV), versi snapshot, nilai, tanggal data |
| **Hypothesis** | id, finding_id, model + versi, label, skor, **atribusi** (SHAP/LIME), fitur masukan, waktu, seed |
| **Validation** | id, finding_id/cluster_id, status manusia, **alasan wajib**, bukti yang dirujuk, validator, waktu |
| **PriorityScore** | finding_id, komponen skor (lihat ADR-0007), total, versi rumus |
| **AuditEvent** | id, aktor, aksi, objek, nilai sebelum/sesudah, waktu, hash rantai |

## 2. Provenance
Setiap angka yang tampil di UI atau laporan harus dapat ditelusuri ke: berkas impor (hash), snapshot intel (versi), atau versi model + seed. Tidak ada nilai yang "dihasilkan" tanpa jejak.

## 3. Status alat (dari sumber)
`Dilaporkan` — apa adanya dari alat. Severity alat disimpan tanpa diubah; pemetaan ke skala internal disimpan terpisah.

## 4. Dua sumbu status yang terpisah

### 4.1 Hipotesis AI (tidak pernah final)
| Label | Arti |
|---|---|
| `Kemungkinan positif benar` | Model menilai temuan kemungkinan nyata |
| `Kemungkinan positif palsu` | Model menilai temuan kemungkinan bukan masalah |
| `Bukti tidak cukup` (abstain) | Keyakinan di bawah ambang terkalibrasi atau konteks kode tidak tersedia |
| `Di luar cakupan model` | Bahasa/CWE tidak didukung model XAI-VD |

UI: lencana bergaris putus-putus + label teks **"Hipotesis AI"**. Tidak pernah memakai ikon centang.

### 4.2 Validasi manusia (satu-satunya status final)
| Status | Syarat |
|---|---|
| `Belum divalidasi` | Default |
| `Terkonfirmasi` | Alasan + minimal satu bukti dirujuk |
| `Positif palsu` | Alasan wajib |
| `Risiko diterima` | Alasan + pemberi keputusan + tanggal tinjau ulang |
| `Perlu bukti tambahan` | Catatan apa yang dibutuhkan |
| `Tidak berlaku` | Alasan wajib (mis. kode mati, di luar cakupan) |
| `Diperbaiki (terverifikasi)` | Hanya otomatis bila impor ulang tidak lagi memuat fingerprint yang sama **dan** dikonfirmasi analis |

## 5. Aturan invarian (diuji otomatis)
1. Hipotesis AI tidak dapat mengubah status validasi manusia.
2. Laporan tidak boleh mencampur kedua sumbu dalam satu kolom.
3. Temuan tanpa Engagement yang sah tidak dapat dibuat.
4. Temuan tidak dapat dihapus satu per satu; penghapusan hanya terjadi sebagai efek menghapus asesmen tempat temuan pertama muncul atau menghapus seluruh proyek (keduanya lewat transaksi purge, audit tetap utuh). Proyek dapat diarsipkan dan diaktifkan kembali; penghapusan proyek atau asesmen tetap diizinkan walau proyek diarsipkan.
5. Ekspor SARIF menaruh status manusia dan hipotesis AI di `properties` yang berbeda (`cybernalar.validation`, `cybernalar.hypothesis`).
