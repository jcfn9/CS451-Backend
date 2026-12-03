#!/usr/bin/env bash
# Configures the Ollama system service for this app:
#   * listens on 127.0.0.1:11434 only (never the internet),
#   * keeps one model loaded and handles one request at a time,
#     which suits a CPU-only OptiPlex.
#
#   sudo ./deployment/ollama/configure-ollama.sh
#
# Settings go in their own systemd drop-in file, so any other Ollama
# configuration on the machine is left alone. Safe to run more than once.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

require_root
have ollama || die "Ollama is not installed. Run install-ollama.sh first."
systemctl list-unit-files ollama.service >/dev/null 2>&1 || die "ollama.service not found. Run install-ollama.sh first."

DROPIN_DIR=/etc/systemd/system/ollama.service.d
DROPIN="$DROPIN_DIR/50-stackunderflow.conf"

case "$OLLAMA_BIND" in
  127.0.0.1:*|localhost:*|"[::1]":*) ;;
  0.0.0.0:*|"[::]":*)
    die "Refusing OLLAMA_BIND=$OLLAMA_BIND: that exposes Ollama on every network. Use a specific LAN IP instead (see README)." ;;
  *)
    warn "OLLAMA_BIND=$OLLAMA_BIND is not localhost. Only do this if the backend runs on another machine, and firewall port ${OLLAMA_BIND##*:} so only that machine can reach it."
    ;;
esac

NEW_CONTENT="# Managed by deployment/ollama/configure-ollama.sh. Edits here are overwritten.
[Service]
Environment=\"OLLAMA_HOST=$OLLAMA_BIND\"
Environment=\"OLLAMA_NUM_PARALLEL=1\"
Environment=\"OLLAMA_MAX_LOADED_MODELS=1\"
"

mkdir -p "$DROPIN_DIR"

if [[ -f "$DROPIN" ]] && [[ "$(cat "$DROPIN")" == "$(printf '%s' "$NEW_CONTENT")" ]]; then
  ok "Service settings already up to date ($DROPIN)"
else
  if [[ -f "$DROPIN" ]]; then
    backup="$DROPIN.bak.$(date +%Y%m%d%H%M%S)"
    cp "$DROPIN" "$backup"
    info "Backed up previous settings to $backup"
  fi
  printf '%s' "$NEW_CONTENT" > "$DROPIN"
  ok "Wrote $DROPIN"
fi

# Warn about other drop-ins that might override OLLAMA_HOST.
for other in "$DROPIN_DIR"/*.conf; do
  [[ "$other" == "$DROPIN" || ! -f "$other" ]] && continue
  if grep -q OLLAMA_HOST "$other"; then
    warn "$other also sets OLLAMA_HOST. Files later in alphabetical order win; check it doesn't expose Ollama."
  fi
done

systemctl daemon-reload
if systemctl is-active --quiet ollama; then
  systemctl restart ollama
  wait_for_api 30 || warn "Ollama did not come back after the restart. Check: sudo journalctl -u ollama -n 50"
fi

if listening_publicly; then
  fail "Ollama is listening on a non-localhost address:"
  ss -ltn | grep 11434 >&2 || true
  [[ "$OLLAMA_BIND" == 127.0.0.1:* ]] && exit 1
else
  ok "Ollama listens on $OLLAMA_BIND"
fi

if have ufw && ufw status 2>/dev/null | grep -q "Status: active"; then
  if ufw status | grep -qE '^11434'; then
    warn "The ufw firewall has a rule for port 11434. Remove it unless the backend is on another machine: sudo ufw status numbered"
  else
    ok "Firewall (ufw) has no rule opening port 11434."
  fi
fi
