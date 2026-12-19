# ADR-0006 — Penjelasan wajib; LLM hanya untuk narasi
- **Status:** Proposed
- **Keputusan:** Hipotesis model hanya ditampilkan bila disertai atribusi (SHAP dan/atau LIME) dan versi model. LLM lokal (opsional) hanya merangkum bukti dan atribusi yang sudah ada; label tidak pernah berasal dari LLM di mode produk. LLM-judge hanya dipakai di Lab sebagai pembanding.
- **Konsekuensi:** (+) keterjelasan dan ketahanan terhadap prompt injection dari kode/komentar. (−) fitur narasi lebih terbatas dibanding asisten LLM penuh.
