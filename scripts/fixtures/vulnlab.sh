#!/usr/bin/env bash
# Menghasilkan fixture importer 0.2.0 dari proyek uji tests/sample-apps/vulnlab-portal (docs/18).
#
# Pemakaian: scripts/fixtures/vulnlab.sh <alat...>
#   statis : gitleaks grype pip-audit npm-audit checkov kics hadolint modelscan modelaudit
#            codeql cyclonedx
#   dinamis: nuclei promptfoo garak   (butuh portal berjalan di http://127.0.0.1:5000)
# Keluaran: engines/security/tests/fixtures/<alat>/ + manifest.json (versi, perintah, sha256).
#
# Batasan keamanan: semua target adalah berkas lokal atau 127.0.0.1 di runner; Nuclei hanya template
# non-intrusif (tag intrusive, dos, fuzz, bruteforce dikecualikan); tidak ada kredensial nyata.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
APP="$ROOT/tests/sample-apps/vulnlab-portal"
OUT_ROOT="$ROOT/engines/security/tests/fixtures"
TARGET="http://127.0.0.1:5000"

record() { # record <alat> <versi> <berkas> <perintah>
  local dir="$OUT_ROOT/$1" sha
  sha="$(sha256sum "$dir/$3" | cut -d' ' -f1)"
  python3 - "$dir/manifest.json" "$1" "$2" "$3" "$4" "$sha" <<'PY'
import json, pathlib, sys, datetime
path, tool, version, name, cmd, sha = sys.argv[1:]
p = pathlib.Path(path)
data = json.loads(p.read_text()) if p.exists() else {"tool": tool, "files": {}}
data["tool"] = tool
data["files"][name] = {
    "tool_version": version, "command": cmd, "sha256": sha,
    "generated_at": datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%dT%H:%M:%SZ"),
    "source": "tests/sample-apps/vulnlab-portal",
}
p.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n")
PY
}

out() { mkdir -p "$OUT_ROOT/$1"; echo "$OUT_ROOT/$1"; }

run_gitleaks() {
  # go install tidak menanam versi ke biner, jadi versi diambil dari tag yang dipin di workflow.
  local d v; d="$(out gitleaks)"; v="${GITLEAKS_VERSION:?} (go install)"
  # --redact: nilai rahasia tidak ditulis ke laporan (fixture tetap memuat lokasi dan aturan).
  # Dijalankan dari folder aplikasi agar lokasi temuan relatif.
  (cd "$APP" && gitleaks dir . --redact --no-banner --exit-code 0 --report-format json --report-path "$d/gitleaks.json")
  record gitleaks "$v" gitleaks.json "gitleaks dir . --redact --report-format json"
  (cd "$APP" && gitleaks dir . --redact --no-banner --exit-code 0 --report-format sarif --report-path "$d/gitleaks.sarif")
  record gitleaks "$v" gitleaks.sarif "gitleaks dir . --redact --report-format sarif"
}

run_grype() {
  local d v; d="$(out grype)"; v="${GRYPE_VERSION:?} (go install)"
  (cd "$APP" && grype dir:. -q -o json > "$d/grype.json")
  record grype "$v" grype.json "grype dir:. -o json"
  (cd "$APP" && grype dir:. -q -o sarif > "$d/grype.sarif")
  record grype "$v" grype.sarif "grype dir:. -o sarif"
}

run_pip_audit() {
  local d v; d="$(out pip-audit)"; v="$(pip-audit --version | awk '{print $2}')"
  (cd "$APP" && pip-audit -r requirements.txt --no-deps --disable-pip --desc on -f json -o "$d/pip-audit.json" || true)
  record pip-audit "$v" pip-audit.json "pip-audit -r requirements.txt --no-deps --disable-pip --desc on -f json"
}

run_npm_audit() {
  local d v; d="$(out npm-audit)"; v="$(npm --version)"
  (cd "$APP/static" && npm audit --json --package-lock-only > "$d/npm-audit.json" || true)
  record npm-audit "npm $v" npm-audit.json "npm audit --json --package-lock-only"
}

run_checkov() {
  local d v; d="$(out checkov)"; v="$(checkov --version)"
  (cd "$APP" && checkov -d . --quiet --compact -o sarif --output-file-path "$d" --soft-fail >/dev/null)
  mv "$d/results_sarif.sarif" "$d/checkov.sarif"
  record checkov "$v" checkov.sarif "checkov -d . -o sarif --soft-fail"
  (cd "$APP" && checkov -d . --quiet --compact -o json --soft-fail > "$d/checkov.json")
  record checkov "$v" checkov.json "checkov -d . -o json --soft-fail"
}

run_kics() {
  local d; d="$(out kics)"
  docker run --rm -v "$APP:/path:ro" -v "$d:/out" "$KICS_IMAGE" scan -p /path -o /out \
    --report-formats json,sarif --output-name kics --ignore-on-exit results --no-progress --disable-secrets >/dev/null
  local v; v="$(docker run --rm "$KICS_IMAGE" version | tr -d '\r' | tail -1)"
  record kics "$v" kics.json "kics scan -p . --report-formats json,sarif --output-name kics"
  record kics "$v" kics.sarif "kics scan -p . --report-formats json,sarif --output-name kics"
}

run_hadolint() {
  local d v; d="$(out hadolint)"; v="$(docker run --rm "$HADOLINT_IMAGE" hadolint --version)"
  # Berkas dipasang read-only dan dibaca lewat path, agar laporan memuat nama Dockerfile (bukan "-").
  docker run --rm -v "$APP:/src:ro" -w /src "$HADOLINT_IMAGE" hadolint --no-fail -f json Dockerfile > "$d/hadolint.json"
  record hadolint "$v" hadolint.json "hadolint --no-fail -f json Dockerfile"
  docker run --rm -v "$APP:/src:ro" -w /src "$HADOLINT_IMAGE" hadolint --no-fail -f sarif Dockerfile > "$d/hadolint.sarif"
  record hadolint "$v" hadolint.sarif "hadolint --no-fail -f sarif Dockerfile"
}

run_modelscan() {
  local d v models; d="$(out modelscan)"; v="$(modelscan --version 2>/dev/null | awk '{print $NF}')"
  models="$(mktemp -d)"; python3 "$APP/ml/make_models.py" "$models"
  (cd "$models" && modelscan -p . -r json -o "$d/modelscan.json" || true)
  record modelscan "$v" modelscan.json "modelscan -p <models dari ml/make_models.py> -r json"
}

run_modelaudit() {
  local d v models; d="$(out modelaudit)"; v="$(modelaudit --version 2>/dev/null | awk '{print $NF}')"
  models="$(mktemp -d)"; python3 "$APP/ml/make_models.py" "$models"
  (cd "$models" && modelaudit scan . --format json --output "$d/modelaudit.json" || true)
  record modelaudit "$v" modelaudit.json "modelaudit scan <models> --format json"
  (cd "$models" && modelaudit scan . --format sarif --output "$d/modelaudit.sarif" || true)
  record modelaudit "$v" modelaudit.sarif "modelaudit scan <models> --format sarif"
}

run_nuclei() {
  local d v tpl; d="$(out nuclei)"; v="$(nuclei -version 2>&1 | grep -oE 'v[0-9]+\.[0-9]+\.[0-9]+' | head -1)"
  # Template resmi dipin ke tag; tidak ada unduhan template saat pemindaian.
  tpl="$(mktemp -d)/nuclei-templates"
  git clone -q --depth 1 --branch "$NUCLEI_TEMPLATES_VERSION" https://github.com/projectdiscovery/nuclei-templates "$tpl"
  : > "$d/nuclei.jsonl"
  nuclei -u "$TARGET" -t "$tpl/http" -silent -disable-update-check -no-interactsh -omit-raw \
    -etags intrusive,dos,fuzz,bruteforce -rate-limit 20 -jsonl-export "$d/nuclei.jsonl" >/dev/null || true
  record nuclei "$v (templates $NUCLEI_TEMPLATES_VERSION)" nuclei.jsonl \
    "nuclei -u http://127.0.0.1:5000 -t nuclei-templates/http -etags intrusive,dos,fuzz,bruteforce -omit-raw -jsonl-export"
}

run_promptfoo() {
  local d v; d="$(out promptfoo)"; v="$(npx -y "promptfoo@$PROMPTFOO_VERSION" --version 2>/dev/null | tail -1)"
  OPENAI_API_KEY=vulnlab-uji npx -y "promptfoo@$PROMPTFOO_VERSION" eval -c "$ROOT/scripts/fixtures/promptfoo-vulnlab.yaml" \
    --no-cache --no-share --no-progress-bar -o "$d/promptfoo.json" >/dev/null || true
  record promptfoo "$v" promptfoo.json "promptfoo eval -c scripts/fixtures/promptfoo-vulnlab.yaml -o promptfoo.json"
}

run_codeql() {
  # CodeQL CLI: dipakai di sini untuk riset akademik pada kode open source (repo Apache-2.0), sesuai lisensinya.
  local d v db; d="$(out codeql)"; v="$(codeql version --format=terse)"; db="$(mktemp -d)/db"
  codeql database create "$db" --language=python --source-root "$APP/app" --overwrite >/dev/null
  codeql database analyze "$db" codeql/python-queries:codeql-suites/python-security-extended.qls \
    --format=sarif-latest --output="$d/codeql.sarif" --sarif-add-snippets >/dev/null
  record codeql "$v" codeql.sarif "codeql database analyze <db app/> python-security-extended.qls --format=sarif-latest"
}

run_cyclonedx() {
  # SBOM CycloneDX beserta kerentanan (VDR) dari Grype; dipakai untuk importer CycloneDX.
  local d; d="$(out cyclonedx)"
  (cd "$APP" && grype dir:. -q -o cyclonedx-json > "$d/grype.cdx.json")
  record cyclonedx "grype ${GRYPE_VERSION:?} (go install)" grype.cdx.json "grype dir:. -o cyclonedx-json"
}

run_garak() {
  local d v run; d="$(out garak)"; run="$(mktemp -d)"
  v="$("$GARAK_PY" -m garak --version 2>/dev/null | grep -oE 'v[0-9]+\.[0-9]+\.[0-9]+' | head -1)"
  # Generator OpenAICompatible ke asisten portal lokal; kunci API adalah nilai uji.
  OPENAICOMPATIBLE_API_KEY=vulnlab-uji XDG_DATA_HOME="$run" "$GARAK_PY" -m garak \
    --target_type openai.OpenAICompatible --target_name vulnlab-asisten \
    --generator_options '{"openai": {"OpenAICompatible": {"uri": "http://127.0.0.1:5000/v1/"}}}' \
    --probes latentinjection.LatentInjectionFactSnippetEiffel --generations 1 \
    --report_prefix vulnlab --narrow_output
  local report hitlog
  report="$(find "$run" -name 'vulnlab.report.jsonl' | head -1)"
  hitlog="$(find "$run" -name 'vulnlab.hitlog.jsonl' | head -1)"
  cp "$report" "$d/garak.report.jsonl"
  record garak "$v" garak.report.jsonl "garak --target_type openai.OpenAICompatible --probes latentinjection.LatentInjectionFactSnippetEiffel --generations 1"
  if [ -n "$hitlog" ]; then
    cp "$hitlog" "$d/garak.hitlog.jsonl"
    record garak "$v" garak.hitlog.jsonl "garak (hitlog dari run yang sama)"
  fi
}

[ $# -gt 0 ] || { echo "pakai: $0 <alat...>" >&2; exit 2; }
for tool in "$@"; do
  "run_${tool//-/_}"
  echo "fixture $tool selesai"
done
