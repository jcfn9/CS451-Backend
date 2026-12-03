#!/usr/bin/env bash
# Downloads the AI model, checks the machine can run it, and tests it.
#
#   ./deployment/ollama/install-model.sh                # default: qwen2.5:3b
#   ./deployment/ollama/install-model.sh gemma3:4b      # another model
#   ./deployment/ollama/install-model.sh gemma3:4b --force   # skip the RAM check
#
# No sudo needed. Safe to run more than once (Ollama skips what it already has).
# Afterwards set "Ollama:Model" in the backend's appsettings to the same name.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

FORCE=false
MODEL="$OLLAMA_MODEL"
for arg in "$@"; do
  case "$arg" in
    --force) FORCE=true ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    -*) die "Unknown option: $arg" ;;
    *) MODEL="$arg" ;;
  esac
done

require_not_root
have ollama || die "Ollama is not installed. Run: sudo ./deployment/ollama/install-ollama.sh"
have curl || die "curl is required."

title "1. Checking Ollama"
ollama_api_up || die "The Ollama API isn't answering at $OLLAMA_URL. Try: sudo systemctl start ollama"
ok "Ollama API is up ($(curl -fsS "$OLLAMA_URL/api/version"))"

title "2. Checking this machine can run $MODEL"
read -r download_gb ram_needed <<<"$(model_requirements "$MODEL")" || true
ram="$(ram_gb)"
models_dir="${OLLAMA_MODELS:-/usr/share/ollama/.ollama/models}"
disk="$(disk_free_gb "$models_dir")"

if [[ -z "${ram_needed:-}" ]]; then
  warn "No size information for $MODEL. Check its size at https://ollama.com/library before continuing."
else
  info "$MODEL needs about ${download_gb} GiB of disk and ${ram_needed} GiB of RAM."
  if (( disk < download_gb + 2 )); then
    die "Only ${disk} GiB free where models are stored ($models_dir). Free up space or pick a smaller model."
  fi
  ok "Disk: ${disk} GiB free"
  if (( ram < ram_needed )); then
    fail "This machine has ${ram} GiB of RAM, but $MODEL needs about ${ram_needed} GiB."
    echo "  Smaller options: qwen2.5:1.5b (about 3 GiB RAM) or qwen2.5:0.5b (about 2 GiB RAM)." >&2
    echo "  Re-run with --force to try anyway." >&2
    [[ "$FORCE" == true ]] || exit 1
    warn "Continuing because of --force."
  else
    ok "RAM: ${ram} GiB"
  fi
fi

title "3. Downloading $MODEL"
is_installed() {
  local list
  list="$(ollama list 2>/dev/null | awk 'NR>1 {print $1}')"
  grep -qxF "$MODEL" <<<"$list" || grep -qxF "$MODEL:latest" <<<"$list"
}

if is_installed; then
  ok "$MODEL is already installed. Checking for updates."
fi
ollama pull "$MODEL"

if is_installed; then
  ok "$MODEL is installed."
else
  die "$MODEL does not appear in 'ollama list' after downloading."
fi

title "4. Testing $MODEL (the first answer is slow while the model loads)"
start=$(date +%s)
reply="$(curl -fsS --max-time 300 "$OLLAMA_URL/api/chat" \
  -H 'Content-Type: application/json' \
  -d "{\"model\":\"$MODEL\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"Reply with the single word: ready\"}]}")" \
  || die "Test request failed. Check: sudo journalctl -u ollama -n 50"
elapsed=$(( $(date +%s) - start ))

if grep -qi '"content"' <<<"$reply"; then
  ok "Model answered in ${elapsed}s."
  (( elapsed > 120 )) && warn "That's slow. If chats time out, raise Ollama:TimeoutSeconds or use a smaller model."
else
  die "Unexpected reply: $reply"
fi

title "Done"
echo "Make sure the backend's appsettings use this model:"
echo "  \"Ai\":     { \"Provider\": \"Ollama\" }"
echo "  \"Ollama\": { \"Model\": \"$MODEL\" }"
echo "Then restart the backend and run: ./deployment/ollama/check-ai.sh"
