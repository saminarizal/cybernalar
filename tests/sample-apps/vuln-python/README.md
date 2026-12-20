# vuln-python — target uji yang sengaja rentan

Proyek kecil ini **sengaja berisi kelemahan** dan hanya dipakai untuk menghasilkan
*fixture* nyata bagi importer CyberNalar (docs/04 §6: "setiap importer memiliki fixture
nyata yang dihasilkan sendiri dari proyek uji").

- Jangan dijalankan di luar mesin uji atau runner CI.
- `web/server.py` hanya mengikat `127.0.0.1` dan dipakai sebagai target pemindaian pasif ZAP
  (spider + passive scan, tanpa active scan) di lingkungan terkendali.
- Versi dependensi di `requirements.txt` sengaja lama agar Trivy dan OSV-Scanner melaporkan
  kerentanan yang benar-benar ada di basis data publik. Jangan dipasang.
- Kredensial dalam kode adalah nilai palsu.

Cara menghasilkan ulang fixture: `scripts/fixtures/generate.sh` (lihat docs/14).
