#!/usr/bin/env bash
# Installs Ollama on Ubuntu Server using the official installer, makes it
# listen on localhost only, and starts it as a system service.
#
#   sudo ./deployment/ollama/install-ollama.sh            # install (skips if present)
#   sudo ./deployment/ollama/install-ollama.sh --upgrade  # re-run the official installer
#
# Safe to run more than once.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

UPGRADE=false
for arg in "$@"; do
  case "$arg" in
    --upgrade) UPGRADE=true ;;
    -h|--help) sed -n '2,9p' "$0"; exit 0 ;;
    *) die "Unknown option: $arg" ;;
  esac
done

require_root

title "1. Checking this machine"
check_os
check_arch
# Ollama itself needs ~4 GiB of disk; models need more (checked by install-model.sh).
check_resources 4 6 /usr/share

title "2. Installing Ollama"
if ! have curl; then
  info "Installing curl"
  apt-get update -qq && apt-get install -y -qq curl ca-certificates
fi

if have ollama && [[ "$UPGRADE" == false ]]; then
  ok "Ollama is already installed ($(ollama --version 2>/dev/null | tail -n1)). Use --upgrade to update it."
else
  installer="$(mktemp)"
  trap 'rm -f "$installer"' EXIT
  info "Downloading the official installer from $OLLAMA_INSTALL_URL"
  curl -fsSL "$OLLAMA_INSTALL_URL" -o "$installer"
  info "Running the official installer (this can take a few minutes)"
  sh "$installer"
  have ollama || die "The installer finished but 'ollama' is not on the PATH."
  ok "Installed $(ollama --version 2>/dev/null | tail -n1)"
fi

title "3. Configuring the service (localhost only)"
"$SCRIPT_DIR/configure-ollama.sh"

title "4. Starting the service"
systemctl enable ollama >/dev/null 2>&1 || true
systemctl restart ollama
if wait_for_api 30; then
  ok "Ollama API is answering at $OLLAMA_URL"
else
  fail "Ollama did not start. Check: sudo journalctl -u ollama -n 50"
  exit 1
fi

title "Done"
echo "Next, download the model (no sudo needed):"
echo "  ./deployment/ollama/install-model.sh"
