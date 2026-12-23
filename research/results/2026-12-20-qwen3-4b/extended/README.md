# Evaluasi lanjutan (2026-12-23)

Dihitung ulang dari rekaman `analyses/` tanpa memanggil model:

    scripts/research/prepare.sh <run>        # hanya bagian dataset; units.jsonl SHA-256 478825f571b13416cc0224750f8a02a3fc3fa62581c56c9117ccbd297830709c
    cd engines/security && uv run python -m lab.extended --units <run>/units.jsonl \
        --results ../../research/results/2026-12-20-qwen3-4b --out ../../research/results/2026-12-20-qwen3-4b/extended

Isi: `extended.json` (klasifikasi + CI bootstrap, McNemar, ablasi, retrieval top-4 kondisi C, peringkat + baseline acak,
efisiensi), `by-category.csv`, `by-tools.csv`, `errors.csv` (setiap kesalahan triase B/C dengan rasional model terpotong 300 karakter).
Ringkasan: docs/qa/experimental-evaluation-report.md.
