#!/usr/bin/env bash
# Health check for the AI setup. Prints what's working and what isn't.
#
#   ./deployment/ollama/check-ai.sh              # checks the default model
#   ./deployment/ollama/check-ai.sh gemma3:4b
#   BACKEND_URL=http://127.0.0.1:5248 ./deployment/ollama/check-ai.sh   # also check the backend
#
# Exit code is 0 only when everything needed for the assistant works.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

MODEL="${1:-$OLLAMA_MODEL}"
problems=0
problem() { fail "$*"; problems=$((problems + 1)); }

title "Machine"
echo "  RAM: $(ram_gb) GiB   CPU threads: $(nproc 2>/dev/null || echo ?)   GPU: $(has_gpu || true)${C_OFF}"
[[ -z "$(has_gpu)" ]] && echo "  (No GPU: CPU-only inference)"

title "Ollama service"
if ! have ollama; then
  problem "Ollama is not installed. Run: sudo ./deployment/ollama/install-ollama.sh"
else
  ok "Installed: $(ollama --version 2>/dev/null | tail -n1)"
fi

if systemctl is-active --quiet ollama 2>/dev/null; then
  ok "Service is running"
else
  problem "Service is not running. Start it: sudo systemctl start ollama"
fi

if systemctl is-enabled --quiet ollama 2>/dev/null; then
  ok "Service starts at boot"
else
  warn "Service won't start at boot. Fix: sudo systemctl enable ollama"
fi

title "Network exposure"
if listening_publicly; then
  if [[ "$OLLAMA_BIND" == 127.0.0.1:* ]]; then
    problem "Ollama is listening on a non-localhost address. Run: sudo ./deployment/ollama/configure-ollama.sh"
  else
    warn "Ollama listens on $OLLAMA_BIND (OLLAMA_BIND is set). Make sure a firewall limits port 11434 to the backend machine."
  fi
else
  ok "Ollama only listens on localhost"
fi

title "API and model"
if ollama_api_up; then
  ok "API answers at $OLLAMA_URL (version $(curl -fsS "$OLLAMA_URL/api/version" | sed -E 's/.*"version":"([^"]+)".*/\1/'))"

  installed="$(curl -fsS "$OLLAMA_URL/api/tags" | grep -oE '"name":"[^"]+"' | cut -d'"' -f4)"
  if grep -qxF "$MODEL" <<<"$installed" || grep -qxF "$MODEL:latest" <<<"$installed"; then
    ok "Model $MODEL is installed"

    start=$(date +%s)
    if reply="$(curl -fsS --max-time 300 "$OLLAMA_URL/api/chat" -H 'Content-Type: application/json' \
         -d "{\"model\":\"$MODEL\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"Say OK\"}]}")" \
       && grep -q '"content"' <<<"$reply"; then
      ok "Test answer in $(( $(date +%s) - start ))s"
    else
      problem "Model did not answer. Check: sudo journalctl -u ollama -n 50"
    fi
  else
    problem "Model $MODEL is not installed. Run: ./deployment/ollama/install-model.sh $MODEL"
    [[ -n "$installed" ]] && echo "  Installed models: $(tr '\n' ' ' <<<"$installed")"
  fi
else
  problem "API is not answering at $OLLAMA_URL"
fi

if [[ -n "${BACKEND_URL:-}" ]]; then
  title "Backend"
  if curl -fsS --max-time 5 "$BACKEND_URL/api/health" >/dev/null; then
    ok "Backend is up at $BACKEND_URL"
    echo "  Sign in on the website and open the AI chat page to check the assistant end to end."
  else
    problem "Backend not reachable at $BACKEND_URL"
  fi
fi

echo
if (( problems == 0 )); then
  ok "${C_BOLD}AI setup looks good.${C_OFF}"
else
  fail "${problems} problem(s) found. See the README's Troubleshooting section."
  exit 1
fi
