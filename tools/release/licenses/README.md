# Teks lisensi standar

Dipakai `third_party_notices.py` untuk paket NuGet yang menyatakan lisensinya hanya sebagai ID SPDX
(`<license type="expression">`) tanpa berkas lisensi di paket, misalnya Avalonia, DocumentFormat.OpenXml,
Microsoft.Data.Sqlite, SQLitePCLRaw, dan Serilog (checklist persetujuan rilis butir 13).

Sumber: `text/MIT.txt` dan `text/Apache-2.0.txt` dari https://github.com/spdx/license-list-data,
commit `8ef412d` (2026-12-16), tanpa perubahan. Untuk MIT, baris hak cipta templat diganti dengan
`<copyright>` dari `.nuspec` paket; bila paket tidak menuliskannya, pemberitahuan menyebut hal itu
dan mencantumkan `<authors>` paket, tanpa mengarang pemegang hak cipta.
