# ADR-0001 — Stack sama dengan CiteNalar
- **Status:** Accepted (2026-12-19, keputusan pengguna); versi: **.NET 11 + MAUI 11** (D4, 2026-12-19)
- **Konteks:** Pengguna sudah membangun dan merilis CiteNalar dengan .NET MAUI Blazor Hybrid + MudBlazor + engine Python FastAPI lokal, dengan pipeline rilis dan pengujian di T470.
- **Keputusan:** CyberNalar memakai stack yang sama: .NET MAUI Blazor Hybrid (Windows + Mac Catalyst), MudBlazor, engine Python FastAPI yang dibundel dan berjalan lokal.
- **Konsekuensi:** (+) pengetahuan, CI, dan komponen dapat dipakai ulang; konsistensi keluarga produk. (−) mewarisi batasan yang sama: ukuran installer, butuh Mac untuk uji, siklus dukungan MAUI pendek (MAUI 10 berakhir 11 Mei 2027) → D4.
