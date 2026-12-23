# vulnlab-portal — target uji yang sengaja rentan

Portal Layanan Kampus & API versi CyberNalar, mengikuti konsep VulnLab milik pemilik proyek. Proyek ini
**sengaja berisi kelemahan** dan hanya dipakai untuk menghasilkan fixture nyata bagi importer 0.2.0
(docs/18). Setiap kelemahan ditandai komentar `VULN:` beserta CWE-nya.

- Jangan di-deploy dan jangan dijalankan di luar mesin uji atau runner CI.
- Aplikasi hanya dipindai lewat `127.0.0.1` di dalam runner. Pemindaian dinamis memakai mode pasif atau
  template non-intrusif; tidak ada otomasi eksploitasi.
- Sink yang dapat merusak (perintah shell, deserialisasi pickle/YAML, unduhan URL) terkunci di balik
  `VULNLAB_UNSAFE_RUNTIME=1`, yang tidak pernah diaktifkan di CI. Pemindai statis tetap melihat polanya.
- Semua kredensial, kunci API, dan "kode admin" adalah nilai palsu.
- Jalankan dengan Python 3.12. Werkzeug 2.2.2 yang dipin tidak berjalan di Python 3.14 (`ast.Str` sudah dihapus).
- Versi dependensi Python (`requirements.txt`) dan npm (`static/package-lock.json`) sengaja lama agar alat
  SCA melaporkan kerentanan yang benar-benar tercatat di basis data publik.
- `app/assistant.py` adalah asisten berbasis aturan (bukan model bahasa) yang meniru prompt injection
  dan kebocoran system prompt, lewat endpoint kompatibel OpenAI `/v1/chat/completions`, sebagai target
  garak, promptfoo, dan PyRIT. Hasil uji terhadapnya menguji format laporan, bukan kualitas alat.
- `ml/make_models.py` membuat berkas model uji untuk ModelScan dan ModelAudit saat CI berjalan.

| Area | Berkas | Untuk alat |
|---|---|---|
| Kode Python | `app/` | Semgrep, Bandit, CodeQL, Gitleaks |
| Dependensi | `requirements.txt`, `static/package-lock.json` | Trivy, Grype, OSV-Scanner, pip-audit, npm audit, Dependency-Check |
| Container dan IaC | `Dockerfile`, `deploy/`, `infra/` | Hadolint, Checkov, KICS, Trivy |
| Aplikasi berjalan | `python -m app.portal` | ZAP (pasif), Nuclei (non-intrusif) |
| Asisten LLM | `/v1/chat/completions` | garak, promptfoo, PyRIT |
| Model ML | `ml/make_models.py` | ModelScan, ModelAudit |
