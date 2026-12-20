#!/usr/bin/env bash
# Menyiapkan eksperimen A-D: klon OWASP Benchmark Python dan sumber basis pengetahuan pada commit yang dipin,
# menjalankan Bandit dan Semgrep (versi dipin), membangun dataset berlabel, dan basis pengetahuan berindeks.
# Pemakaian: scripts/research/prepare.sh <folder-run>   (membutuhkan uv, git, curl; Ollama untuk embedding)
set -euo pipefail

RUN="${1:?folder run}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WORK="${RUNNER_TEMP:-/tmp}/cn-research"
mkdir -p "$RUN" "$WORK"

BENCH_COMMIT="f1291485808b66e20ddb6b01b10dc71b3df8c8ba"     # OWASP Benchmark Python v0.1 (2026-05-19)
RULES_COMMIT="bcee624f7732fd29d7fea9a3256a4aa9d3a9bbe3"     # semgrep/semgrep-rules (2026-12-14)
CHEATSHEETS_COMMIT="b719b7ef2f74624981d6d9108683b4c810a70217" # OWASP CheatSheetSeries
TOP10_COMMIT="3a31f35346c3f4e90f350395124382fa53af2afe"       # OWASP Top10 (berisi 2025/docs/en)
BANDIT_VERSION="1.9.4"
SEMGREP_VERSION="1.190.0"

clone() { # url commit dir
  git init -q "$3" && git -C "$3" fetch -q --depth 1 "$1" "$2" && git -C "$3" checkout -q FETCH_HEAD
}
[ -d "$WORK/BenchmarkPython" ] || clone https://github.com/OWASP-Benchmark/BenchmarkPython.git "$BENCH_COMMIT" "$WORK/BenchmarkPython"
[ -d "$WORK/semgrep-rules" ] || clone https://github.com/semgrep/semgrep-rules.git "$RULES_COMMIT" "$WORK/semgrep-rules"
[ -d "$WORK/CheatSheetSeries" ] || clone https://github.com/OWASP/CheatSheetSeries.git "$CHEATSHEETS_COMMIT" "$WORK/CheatSheetSeries"
[ -d "$WORK/Top10" ] || clone https://github.com/OWASP/Top10.git "$TOP10_COMMIT" "$WORK/Top10"

# Pemindai dijalankan di luar CyberNalar (ADR-0002): ini persiapan data riset, bukan fitur aplikasi.
uv tool install --quiet "bandit==${BANDIT_VERSION}"
uv tool install --quiet "semgrep==${SEMGREP_VERSION}"
(cd "$WORK/BenchmarkPython" && bandit -q -r testcode -f json -o "$RUN/bandit.json" || true)
RULES="$WORK/rules"; rm -rf "$RULES"; mkdir -p "$RULES"
(cd "$WORK/semgrep-rules" && find python -name '*.yaml' -exec cp --parents {} "$RULES" \;)
(cd "$WORK/BenchmarkPython" && semgrep scan --metrics=off --disable-version-check --config "$RULES" \
   --json -o "$RUN/semgrep.json" -q testcode || true)

VERSIONS=$(printf '{"bandit":"%s","semgrep":"%s","semgrep_rules_commit":"%s"}' \
  "$(bandit --version | head -1 | awk '{print $2}')" "$(semgrep --version)" "$RULES_COMMIT")
cd "$ROOT/engines/security"
uv run --frozen python -m lab.run dataset --bench "$WORK/BenchmarkPython" --reports "$RUN/bandit.json" "$RUN/semgrep.json" \
  --out "$RUN" --bench-commit "$BENCH_COMMIT" --scanner-versions "$VERSIONS"

# Sumber basis pengetahuan resmi. CWE dan NIST diunduh dari situs penerbitnya.
curl -fsSL -o "$WORK/cwec_latest.xml.zip" https://cwe.mitre.org/data/xml/cwec_latest.xml.zip
curl -fsSL -o "$WORK/NIST.SP.800-218.pdf" https://nvlpubs.nist.gov/nistpubs/SpecialPublications/NIST.SP.800-218.pdf
sha256sum "$WORK/cwec_latest.xml.zip" "$WORK/NIST.SP.800-218.pdf" | tee "$RUN/kb-downloads.sha256"
EMBED_ARGS=()
if command -v ollama >/dev/null 2>&1; then EMBED_ARGS=(--embed-model "${EMBED_MODEL:-nomic-embed-text}"); fi
uv run --frozen python -m lab.run kb --out "$RUN/kb" --cheatsheets "$WORK/CheatSheetSeries" --top10 "$WORK/Top10" \
  --cwe-xml "$WORK/cwec_latest.xml.zip" --nist "$WORK/NIST.SP.800-218.pdf" "${EMBED_ARGS[@]}"
