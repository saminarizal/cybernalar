# 13 — Troubleshooting Guide

> Untuk pengguna, lihat juga manual pengguna §10. Dokumen ini menambahkan diagnosis dan masalah pengembang.

## 1. Lokasi diagnostik
| Butir | Lokasi |
|---|---|
| Log aplikasi (Serilog CLEF, rotasi harian) | `<data>/logs/` |
| Laporan crash lokal | `<data>/logs/crash/crash-*.txt` (maksimal 20 berkas; path disamarkan, tanpa pesan exception) |
| Status basis data | Settings > Preferences > Local database (versi skema, `PRAGMA integrity_check`, checksum migrasi) |
| Status engine | Sidebar kiri bawah; `CyberNalar --check-engine` |
| Integritas bukti | Evidence > **Verify all hashes** |
| Rantai audit | Verifikasi rantai audit dari aplikasi |

`<data>` adalah `%LOCALAPPDATA%\CyberNalar` di Windows atau `~/Library/Application Support/CyberNalar` di macOS.

## 2. Masalah pengguna
| Gejala | Penyebab | Tindakan |
|---|---|---|
| SmartScreen atau Gatekeeper menolak | Paket belum bertanda tangan | Periksa checksum, lalu izinkan (manual §5) |
| Installer diblokir sepenuhnya di Windows 11 | Smart App Control | Installer 0.2.0 tidak dapat dipakai di perangkat itu |
| Engine tidak berjalan | Proses engine gagal mulai, misalnya diblokir antivirus | Buka ulang aplikasi, jalankan `--check-engine`, periksa log |
| Impor ditolak `hash_mismatch` | Berkas berubah saat disalin | Impor ulang dari berkas asli |
| Impor ditolak `too_large` | Berkas melebihi 200 MB | Pecah laporan atau saring di alat |
| Impor ditolak `unsupported_format` | Format tidak dikenali | Pilih format manual atau ekspor ulang dalam format yang didukung (metodologi §4) |
| Temuan tidak muncul | Di luar cakupan atau di luar masa otorisasi; dikarantina | Periksa aturan cakupan, root proyek, dan masa otorisasi |
| Impor kedua ditolak | Laporan yang sama sudah diimpor ke asesmen itu | Wajar; laporan identik tidak diimpor dua kali |
| Analisis AI `model_unavailable` | Ollama mati atau model belum diunduh | Jalankan Ollama, `ollama pull qwen3:4b`, lalu **Test connection** |
| Analisis AI `timeout` | Model lambat di CPU | Naikkan **Timeout**; analisis lebih sedikit temuan |
| Analisis gagal `model_output_invalid` | Keluaran model tidak sesuai skema setelah satu perbaikan | Analisis ulang; pertimbangkan model lain |
| `consent_required` | Model jarak jauh tanpa persetujuan proyek | Beri persetujuan di **Cloud consent**, atau pakai model lokal |
| Kunci API hilang | Kunci hanya disimpan selama aplikasi terbuka | Masukkan lagi setelah aplikasi dibuka |
| Kolom Score kosong | Peringkat belum dihitung | Konfirmasi temuan, lalu **Calculate ranking** |
| Fix verified ditolak | Masih ada item remediasi terbuka | Verifikasi lewat item remediasi |
| Basis data gagal dibuka | Berkas rusak | Aplikasi menolak tanpa mengubah berkas; pulihkan dari cadangan |

## 3. Masalah pengembang
| Gejala | Penyebab | Tindakan |
|---|---|---|
| `NU1004` atau lock file tidak cocok di CI | `packages.lock.json` tidak sesuai `Directory.Packages.props` | Jalankan restore tanpa locked mode secara lokal (`CYBERNALAR_LOCK_BOOTSTRAP=true` di CI bila perlu), lalu commit lock file |
| `uv sync --locked` gagal | `uv.lock` tidak sesuai `pyproject.toml` | `uv lock`, lalu commit |
| `sync_formats.py --check` gagal | Format importer baru belum ditambahkan di semua tempat | Tambahkan ke registri engine, skema IPC, migrasi, `ImportFormats.cs`, dan katalog alat |
| `build_tokens.py --check` gagal | Berkas turunan disunting manual atau kontras di bawah AA | Ubah `tokens.json`, lalu bangkitkan ulang |
| Uji symlink dilewati di Windows | Membuat symlink memerlukan hak khusus | Wajar (`skipif`) |
| Analisis terpotong tanpa galat | Konteks bawaan Ollama terlalu kecil | Set `num_ctx` eksplisit (bawaan 8192) |
| JSON model tidak valid dengan qwen3 | Mode penalaran panjang aktif | `think=false` (bawaan) |
| Job macOS dibatalkan "not acquired by Runner" | Kapasitas runner GitHub | Jalankan ulang job yang gagal (`gh run rerun --failed`) |
| Basis data terkunci di Windows setelah gagal dibuka | Pool koneksi | Sudah diperbaiki (DEF-QA-10); pastikan `ClearPool` dipanggil di jalur galat |
| Kamus data tidak sesuai migrasi | Generator tidak dijalankan | `python3 tools/db/gen_data_dictionary.py` |

## 4. Melaporkan masalah
Gunakan halaman Issues di repositori GitHub. Sertakan versi aplikasi dan engine, OS, langkah reproduksi, dan potongan log. Jangan sertakan kode sumber, hasil pemindaian, atau rahasia yang belum disamarkan. Kerentanan keamanan dilaporkan sesuai `SECURITY.md`.
