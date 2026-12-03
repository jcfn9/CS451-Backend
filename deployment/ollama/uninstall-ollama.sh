#!/usr/bin/env bash
# Removes Ollama.
#
#   sudo ./deployment/ollama/uninstall-ollama.sh           # remove the program, keep downloaded models
#   sudo ./deployment/ollama/uninstall-ollama.sh --purge   # also delete models and the ollama user
#   add --yes to skip the confirmation question
#
# The budgeting website keeps working afterwards; the assistant just reports
# itself as unavailable (or switch "Ai:Provider" to "Mock").
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

PURGE=false
YES=false
for arg in "$@"; do
  case "$arg" in
    --purge) PURGE=true ;;
    --yes|-y) YES=true ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    *) die "Unknown option: $arg" ;;
  esac
done

require_root

echo "This will stop and remove Ollama."
[[ "$PURGE" == true ]] && echo "It will ALSO delete all downloaded models (/usr/share/ollama) and the 'ollama' user."
if [[ "$YES" != true ]]; then
  read -r -p "Continue? [y/N] " answer
  [[ "$answer" =~ ^[Yy]$ ]] || { echo "Cancelled."; exit 0; }
fi

if systemctl list-unit-files ollama.service >/dev/null 2>&1; then
  systemctl stop ollama 2>/dev/null || true
  systemctl disable ollama 2>/dev/null || true
  ok "Service stopped"
fi

rm -f /etc/systemd/system/ollama.service.d/50-stackunderflow.conf
rmdir /etc/systemd/system/ollama.service.d 2>/dev/null || true
rm -f /etc/systemd/system/ollama.service
systemctl daemon-reload
ok "Service files removed"

for bin in /usr/local/bin/ollama /usr/bin/ollama /bin/ollama; do
  [[ -e "$bin" ]] && rm -f "$bin" && ok "Removed $bin"
done
for lib in /usr/local/lib/ollama /usr/lib/ollama; do
  [[ -d "$lib" ]] && rm -rf "$lib" && ok "Removed $lib"
done

if [[ "$PURGE" == true ]]; then
  rm -rf /usr/share/ollama
  id ollama >/dev/null 2>&1 && userdel ollama 2>/dev/null || true
  getent group ollama >/dev/null 2>&1 && groupdel ollama 2>/dev/null || true
  ok "Models and the ollama user removed"
else
  info "Downloaded models were kept in /usr/share/ollama (use --purge to delete them)."
fi

ok "Ollama uninstalled."
