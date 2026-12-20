#!/usr/bin/env bash
# Memasang Ollama versi $OLLAMA_VERSION dan memastikan server berjalan di 127.0.0.1:11434.
# Penginstal resmi membuat layanan systemd; di runner tanpa systemd aktif, server dijalankan langsung.
set -euo pipefail
: "${OLLAMA_VERSION:?OLLAMA_VERSION wajib di-set}"
curl -fsSL https://ollama.com/install.sh | OLLAMA_VERSION="$OLLAMA_VERSION" sh
ollama --version || true
if ! curl -fsS http://127.0.0.1:11434/api/version >/dev/null 2>&1; then
  OLLAMA_HOST=127.0.0.1:11434 nohup ollama serve >"${RUNNER_TEMP:-/tmp}/ollama-serve.log" 2>&1 &
fi
for _ in $(seq 1 60); do
  if curl -fsS http://127.0.0.1:11434/api/version >/dev/null 2>&1; then
    curl -fsS http://127.0.0.1:11434/api/version; echo
    exit 0
  fi
  sleep 1
done
echo "Server Ollama tidak merespons dalam 60 detik" >&2
cat "${RUNNER_TEMP:-/tmp}/ollama-serve.log" >&2 || true
exit 1
