# ADR-0008 — Platform yang didukung
- **Status:** Proposed (mengikuti keputusan CiteNalar)
- **Keputusan:** Windows 10/11 x64 dan macOS Apple Silicon **macOS 14 (Sonoma) atau lebih baru** (Mac Catalyst SDK .NET 11 mensyaratkan minimum 17.0; ditemukan di CI Phase 1). macOS Intel, Windows ARM64, dan Linux tidak didukung di v1. Dukungan macOS hanya diklaim setelah diuji di perangkat nyata.
- **Konsekuensi:** (+) matriks uji kecil. (−) sebagian pengguna tidak terlayani.
