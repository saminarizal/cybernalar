# ADR-0008 — Platform yang didukung
- **Status:** Revisi 2026-12-20 mengikuti ADR-0011 (Avalonia). Versi sebelumnya untuk MAUI disimpan di riwayat git.
- **Keputusan:** Target v1: Windows 11 x64 (Avalonia Tier 1 untuk 24H2), Windows 10 22H2 (Tier 2), macOS 14/15 (Tier 2) dan macOS 26 (Tier 1) pada Apple Silicon, serta Linux x64 (Ubuntu 25.x dan Debian 13 adalah Tier 1 Avalonia; Ubuntu 24.04 LTS diuji sendiri). Linux dan macOS hanya diklaim didukung setelah lolos uji di perangkat nyata; sampai itu statusnya "eksperimental". ARM64 Windows dan Linux menyusul.
- **Konsekuensi:** (+) Linux masuk cakupan, sesuai lingkungan riset. (−) matriks uji tiga OS; perilaku penyimpan kredensial berbeda di Linux (ADR-0015).
