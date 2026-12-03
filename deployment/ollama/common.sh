# Shared helpers for the Ollama scripts. Sourced, not run directly.
# shellcheck shell=bash

# ---------- Settings (override with environment variables or ai.env) ----------

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Optional local overrides, e.g. OLLAMA_MODEL=gemma3:4b. Not committed.
if [[ -f "$SCRIPT_DIR/ai.env" ]]; then
  # shellcheck disable=SC1091
  source "$SCRIPT_DIR/ai.env"
fi

OLLAMA_MODEL="${OLLAMA_MODEL:-qwen2.5:3b}"
# Address Ollama listens on. Keep it on localhost unless the ASP.NET app runs
# on a different machine (see README "Backend on another machine").
OLLAMA_BIND="${OLLAMA_BIND:-127.0.0.1:11434}"
OLLAMA_URL="${OLLAMA_URL:-http://$OLLAMA_BIND}"
OLLAMA_INSTALL_URL="https://ollama.com/install.sh"

# ---------- Output ----------

if [[ -t 1 ]]; then
  C_RED=$'\e[31m'; C_GREEN=$'\e[32m'; C_YELLOW=$'\e[33m'; C_BLUE=$'\e[34m'; C_BOLD=$'\e[1m'; C_OFF=$'\e[0m'
else
  C_RED=""; C_GREEN=""; C_YELLOW=""; C_BLUE=""; C_BOLD=""; C_OFF=""
fi

info()  { echo "${C_BLUE}==>${C_OFF} $*"; }
ok()    { echo "${C_GREEN}[ OK ]${C_OFF} $*"; }
warn()  { echo "${C_YELLOW}[WARN]${C_OFF} $*" >&2; }
fail()  { echo "${C_RED}[FAIL]${C_OFF} $*" >&2; }
die()   { fail "$*"; exit 1; }
title() { echo; echo "${C_BOLD}$*${C_OFF}"; }

# ---------- Checks ----------

require_root() {
  [[ $EUID -eq 0 ]] || die "Run this script with sudo: sudo $0 $*"
}

require_not_root() {
  if [[ $EUID -eq 0 ]]; then
    warn "You don't need sudo for this script. Continuing anyway."
  fi
}

have() { command -v "$1" >/dev/null 2>&1; }

check_os() {
  [[ "$(uname -s)" == "Linux" ]] || die "This script supports Ubuntu Linux only (found $(uname -s))."
  [[ -r /etc/os-release ]] || die "Cannot read /etc/os-release to identify the OS."
  # shellcheck disable=SC1091
  . /etc/os-release
  if [[ "${ID:-}" == "ubuntu" ]]; then
    ok "OS: ${PRETTY_NAME:-Ubuntu}"
  elif [[ " ${ID_LIKE:-} " == *" ubuntu "* || " ${ID_LIKE:-} " == *" debian "* || "${ID:-}" == "debian" ]]; then
    warn "OS: ${PRETTY_NAME:-unknown}. Not Ubuntu, but Debian-based, so it should work."
  else
    die "Unsupported OS: ${PRETTY_NAME:-unknown}. These scripts are written for Ubuntu Server."
  fi
  have systemctl || die "systemd is required (systemctl not found)."
}

check_arch() {
  local arch
  arch="$(uname -m)"
  case "$arch" in
    x86_64|amd64)  ok "CPU architecture: $arch" ;;
    aarch64|arm64) ok "CPU architecture: $arch" ;;
    *) die "Unsupported CPU architecture: $arch (Ollama needs x86_64 or arm64)." ;;
  esac
  local cores
  cores="$(nproc 2>/dev/null || echo "?")"
  info "CPU: $(grep -m1 'model name' /proc/cpuinfo 2>/dev/null | cut -d: -f2- | sed 's/^ //' || echo unknown), $cores threads"
  if grep -qw avx2 /proc/cpuinfo 2>/dev/null; then
    ok "CPU supports AVX2 (good for CPU-only inference)."
  elif [[ "$arch" == "x86_64" ]]; then
    warn "CPU lacks AVX2. Models will run, but slowly. Prefer a 1B-1.5B model."
  fi
}

# Total RAM in whole GiB.
ram_gb() {
  awk '/MemTotal/ { printf "%d", $2 / 1024 / 1024 + 0.5 }' /proc/meminfo
}

# Free disk space in whole GiB for the filesystem holding $1.
disk_free_gb() {
  local path="$1"
  while [[ ! -e "$path" ]]; do path="$(dirname "$path")"; done
  df -Pk "$path" | awk 'NR==2 { printf "%d", $4 / 1024 / 1024 }'
}

has_gpu() {
  if have nvidia-smi && nvidia-smi -L >/dev/null 2>&1; then
    echo "NVIDIA"
  elif [[ -d /sys/module/amdgpu ]] && ls /dev/kfd >/dev/null 2>&1; then
    echo "AMD"
  else
    echo ""
  fi
}

check_resources() {
  local min_ram="$1" min_disk="$2" disk_path="${3:-/usr/share}"
  local ram disk gpu
  ram="$(ram_gb)"
  disk="$(disk_free_gb "$disk_path")"
  gpu="$(has_gpu)"

  if (( ram >= min_ram )); then ok "RAM: ${ram} GiB"; else warn "RAM: ${ram} GiB (recommended at least ${min_ram} GiB)"; fi
  if (( disk >= min_disk )); then ok "Free disk: ${disk} GiB"; else die "Free disk: ${disk} GiB. Need at least ${min_disk} GiB."; fi
  if [[ -n "$gpu" ]]; then ok "GPU detected: $gpu (Ollama will use it automatically)."; else info "No dedicated GPU found: Ollama will run on the CPU, which is fine for small models."; fi
}

# Approximate needs per model: "<download GiB> <RAM GiB needed>".
model_requirements() {
  case "$1" in
    qwen2.5:0.5b)              echo "1 2" ;;
    qwen2.5:1.5b|llama3.2:1b)  echo "1 3" ;;
    gemma3:1b)                 echo "1 3" ;;
    qwen2.5:3b|llama3.2:3b|llama3.2) echo "2 4" ;;
    gemma3:4b)                 echo "4 6" ;;
    qwen2.5:7b|llama3.1:8b)    echo "5 8" ;;
    *)                         echo "" ;;
  esac
}

ollama_api_up() {
  curl -fsS --max-time 3 "$OLLAMA_URL/api/version" >/dev/null 2>&1
}

wait_for_api() {
  local seconds="${1:-30}"
  for ((i = 0; i < seconds; i++)); do
    ollama_api_up && return 0
    sleep 1
  done
  return 1
}

# True if Ollama is listening on anything other than loopback.
listening_publicly() {
  have ss || return 1
  local addresses
  addresses="$(ss -ltnH 2>/dev/null | awk '{print $4}' | grep -E ':11434$' || true)"
  [[ -n "$addresses" ]] && grep -vqE '^(127\.0\.0\.1|\[::1\]):11434$' <<<"$addresses"
}
