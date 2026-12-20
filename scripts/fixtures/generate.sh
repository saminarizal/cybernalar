#!/usr/bin/env bash
# Menghasilkan fixture importer dari proyek uji tests/sample-apps/vuln-python.
#
# Pemakaian: scripts/fixtures/generate.sh <alat...>   alat: bandit semgrep trivy osv zap
# Keluaran : engines/security/tests/fixtures/<alat>/ + manifest.json (versi, perintah, sha256).
#
# Batasan keamanan (docs/14 §5): semua target adalah berkas lokal atau server 127.0.0.1;
# ZAP hanya spider + passive scan (tanpa active scan); tidak ada kredensial.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
APP="$ROOT/tests/sample-apps/vuln-python"
OUT_ROOT="$ROOT/engines/security/tests/fixtures"
RULES="$ROOT/scripts/fixtures/semgrep-rules.yml"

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
    "source": "tests/sample-apps/vuln-python",
}
p.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n")
PY
}

run_bandit() {
  local dir="$OUT_ROOT/bandit" v; mkdir -p "$dir"; v="$(bandit --version | head -1 | awk '{print $2}')"
  (cd "$APP" && bandit -q -r src -f json -o "$dir/bandit.json" || true)
  record bandit "$v" bandit.json "bandit -q -r src -f json"
  (cd "$APP" && bandit -q -r src -f sarif -o "$dir/bandit.sarif" || true)
  record bandit "$v" bandit.sarif "bandit -q -r src -f sarif"
}

run_semgrep() {
  # Semgrep memakai akar git sebagai akar proyek dan aturan .semgrepignore bawaannya
  # mengabaikan tests/; karena itu proyek uji disalin ke direktori sementara di luar git.
  local dir="$OUT_ROOT/semgrep" v work; mkdir -p "$dir"; v="$(semgrep --version | tail -1)"
  work="$(mktemp -d)"; cp -r "$APP/src" "$work/"; cp "$RULES" "$work/cybernalar-rules.yml"
  export SEMGREP_ENABLE_VERSION_CHECK=0 SEMGREP_SEND_METRICS=off
  (cd "$work" && semgrep scan --metrics=off --disable-version-check --config cybernalar-rules.yml --json \
      --json-output="$dir/semgrep.json" src >/dev/null || true)
  record semgrep "$v" semgrep.json "semgrep scan --metrics=off --config scripts/fixtures/semgrep-rules.yml --json src"
  (cd "$work" && semgrep scan --metrics=off --disable-version-check --config cybernalar-rules.yml --sarif \
      --sarif-output="$dir/semgrep.sarif" src >/dev/null || true)
  record semgrep "$v" semgrep.sarif "semgrep scan --metrics=off --config scripts/fixtures/semgrep-rules.yml --sarif src"
  rm -rf "$work"
}

run_trivy() {
  local dir="$OUT_ROOT/trivy" v; mkdir -p "$dir"; v="$(trivy --version | head -1 | awk '{print $2}')"
  (cd "$APP" && trivy fs --quiet --scanners vuln,misconfig,secret --format json \
      --output "$dir/trivy-fs.json" .)
  record trivy "$v" trivy-fs.json "trivy fs --scanners vuln,misconfig,secret --format json ."
  (cd "$APP" && trivy fs --quiet --scanners vuln,misconfig,secret --format sarif \
      --output "$dir/trivy-fs.sarif" .)
  record trivy "$v" trivy-fs.sarif "trivy fs --scanners vuln,misconfig,secret --format sarif ."
}

run_osv() {
  local dir="$OUT_ROOT/osv-scanner" v; mkdir -p "$dir"
  v="$(osv-scanner --version | grep -Eo '[0-9]+\.[0-9]+\.[0-9]+' | head -1)"
  (cd "$APP" && osv-scanner scan source --format json -r . > "$dir/osv.json" || true)
  record osv-scanner "$v" osv.json "osv-scanner scan source --format json -r ."
  (cd "$APP" && osv-scanner scan source --format sarif -r . > "$dir/osv.sarif" || true)
  record osv-scanner "$v" osv.sarif "osv-scanner scan source --format sarif -r ."
}

run_zap() {
  # Memerlukan Docker. Target: server 127.0.0.1 milik proyek uji; hanya pemindaian pasif.
  local dir="$OUT_ROOT/zap" image="${ZAP_IMAGE:?set ZAP_IMAGE to a digest-pinned image}" port=8765 pid v
  mkdir -p "$dir"; local work; work="$(mktemp -d)"
  python3 "$APP/web/server.py" "$port" & pid=$!
  trap 'kill $pid 2>/dev/null || true' RETURN
  sleep 1
  sed "s/__PORT__/$port/g" "$ROOT/scripts/fixtures/zap-plan.yaml" > "$work/plan.yaml"
  chmod 777 "$work"
  docker run --rm --network host -v "$work:/zap/wrk:rw" "$image" \
    zap.sh -cmd -autorun /zap/wrk/plan.yaml
  v="$(docker run --rm "$image" zap.sh -cmd -version 2>/dev/null | tail -1 | tr -d '\r')"
  cp "$work/zap.json" "$dir/zap.json"; cp "$work/zap.sarif.json" "$dir/zap.sarif"
  record zap "$v" zap.json "zap.sh -cmd -autorun scripts/fixtures/zap-plan.yaml (traditional-json)"
  record zap "$v" zap.sarif "zap.sh -cmd -autorun scripts/fixtures/zap-plan.yaml (sarif-json)"
}

for tool in "$@"; do
  case "$tool" in
    bandit) run_bandit ;; semgrep) run_semgrep ;; trivy) run_trivy ;; osv) run_osv ;; zap) run_zap ;;
    *) echo "alat tidak dikenal: $tool" >&2; exit 2 ;;
  esac
done
