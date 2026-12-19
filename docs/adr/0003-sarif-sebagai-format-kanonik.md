# ADR-0003 — SARIF 2.1.0 sebagai format kanonik
- **Status:** Proposed
- **Konteks:** Banyak alat mengekspor SARIF 2.1.0 (standar OASIS); format asli alat kadang memuat informasi tambahan.
- **Keputusan:** Importer generik SARIF 2.1.0 menjadi jalur utama. Adaptor khusus hanya ditambahkan bila format asli memberi informasi penting yang tidak ada di SARIF alat tersebut. Model internal (03) tetap independen dari SARIF. Ekspor SARIF menaruh status CyberNalar di `properties.cybernalar.*`.
- **Konsekuensi:** (+) dukungan alat luas dengan satu parser; interoperabilitas dengan GitHub/GitLab code scanning. (−) variasi cara alat mengisi SARIF (CWE, fingerprint) tetap perlu fixture per alat.
