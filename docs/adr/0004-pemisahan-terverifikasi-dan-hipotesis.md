# ADR-0004 — Pemisahan temuan terverifikasi dan hipotesis AI
- **Status:** Proposed (menjabarkan prinsip inti 2 dan 9)
- **Keputusan:** Dua sumbu status terpisah (03 §4). Hanya manusia yang dapat memberi status final; setiap perubahan butuh alasan dan tercatat di audit log. Hipotesis AI memiliki tampilan visual berbeda dan bagian laporan sendiri.
- **Konsekuensi:** (+) tidak ada keputusan AI yang tampil sebagai fakta; mendukung evaluasi riset (label manusia vs model). (−) analis tetap harus memvalidasi; tidak ada "auto-close" berbasis AI.
