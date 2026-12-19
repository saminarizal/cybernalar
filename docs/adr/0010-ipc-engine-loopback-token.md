# ADR-0010 — IPC engine via loopback + token
- **Status:** Accepted (Phase 1, 2026-12-19; pola yang sama dengan CiteNalar)
- **Keputusan:** Engine Python mendengarkan `127.0.0.1` di port acak; engine membuat token acak 256-bit per sesi dan mengirimkannya bersama port dalam baris handshake JSON pertama di stdout (pipa yang hanya dibaca proses induk; tidak pernah ke log); setiap permintaan wajib membawa token; header `Host` diperiksa untuk mencegah DNS rebinding; engine mati bila proses induk berhenti.
- **Konsekuensi:** (+) proses lokal lain dan halaman web tidak dapat memanggil engine. (−) perlu penanganan port dan restart engine.
