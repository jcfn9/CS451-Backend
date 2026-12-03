# Running the AI assistant on the OptiPlex (Ubuntu + Ollama)

The budgeting site's AI assistant talks to [Ollama](https://docs.ollama.com/), which runs an
open-weight model locally. Until Ollama is set up, the backend runs in **Mock** mode (canned,
deterministic answers built from the user's real data through the same tools), and the rest of
the site works either way.

```
Browser ──> ASP.NET backend (/api/ai/...) ──> Ollama on 127.0.0.1:11434 ──> model (qwen2.5:3b)
            signs users in, looks up their      never reachable from
            data, runs approved tools           the internet
```

## Quick start

On the OptiPlex, from the backend repository folder:

```bash
chmod +x deployment/ollama/*.sh
sudo ./deployment/ollama/install-ollama.sh   # installs Ollama, localhost only, starts the service
./deployment/ollama/install-model.sh         # downloads qwen2.5:3b and tests it (no sudo)
./deployment/ollama/check-ai.sh              # confirms everything works
```

Then switch the backend from Mock to Ollama (next section) and restart it.

| Script | Needs sudo | What it does |
|---|---|---|
| `install-ollama.sh` | yes | Checks OS, CPU, RAM and disk; installs Ollama with the official installer (skips if already installed; `--upgrade` to update); runs `configure-ollama.sh`; enables and starts the service. |
| `configure-ollama.sh` | yes | Writes `/etc/systemd/system/ollama.service.d/50-stackunderflow.conf`: listen on `127.0.0.1:11434`, one model loaded, one request at a time. Backs up the file if it changed. Doesn't touch other Ollama settings. |
| `install-model.sh [model] [--force]` | no | Checks there's enough RAM and disk for the model, downloads it, checks it's listed, and runs a test prompt. |
| `check-ai.sh [model]` | no | Reports service status, start-at-boot, network exposure, API, model, and a test answer. Exits non-zero if anything needed is broken. Set `BACKEND_URL=http://127.0.0.1:5248` to check the backend too. |
| `uninstall-ollama.sh [--purge] [--yes]` | yes | Removes Ollama. Keeps downloaded models unless `--purge`. |

All scripts are safe to run more than once.

## Switching the backend from Mock to Ollama

Settings live in the backend's `appsettings*.json` (or environment variables, e.g. `Ai__Provider=Ollama`).

* `appsettings.json` already says `"Ai": { "Provider": "Ollama" }`.
* `appsettings.Development.json` overrides that with `"Provider": "Mock"` for local development.

So on the OptiPlex, run the backend with `ASPNETCORE_ENVIRONMENT=Production` (or remove the
Development override), or copy `appsettings.Production.example.json` from this folder to
`backend/appsettings.Production.json`. Restart the backend afterwards.

To check from a signed-in browser session: the chat page shows "demo mode" while on Mock and drops
it once Ollama answers. `GET /api/ai/status` reports `provider`, `available` and `modelAvailable`.

To turn the assistant off without uninstalling anything, set `"Ollama": { "Enabled": false }`.

## Changing the model

1. `./deployment/ollama/install-model.sh gemma3:4b`
2. Set `"Ollama": { "Model": "gemma3:4b" }` in the backend's settings.
3. Restart the backend and run `./deployment/ollama/check-ai.sh gemma3:4b`.

To make another model the scripts' default, create `deployment/ollama/ai.env` (not committed)
containing `OLLAMA_MODEL=gemma3:4b`.

Rough guide for a CPU-only OptiPlex:

| Model | Download | RAM needed | Notes |
|---|---|---|---|
| `qwen2.5:0.5b` | ~0.4 GB | 2 GB | Very fast, weak at tool use. Last resort. |
| `qwen2.5:1.5b` | ~1 GB | 3 GB | For 4 GB machines or old CPUs without AVX2. |
| `qwen2.5:3b` (default) | ~1.9 GB | 4 GB | Good balance; handles tool calling. |
| `llama3.2:3b` | ~2 GB | 4 GB | Similar size; worth benchmarking against qwen2.5:3b. |
| `gemma3:4b` | ~3.3 GB | 6 GB | Often better answers; slower on CPU. Check it supports tools in your Ollama version. |

The assistant depends on **tool calling** (that's how it reads the user's data), so pick a model
whose Ollama library page lists "tools". Bigger isn't always better on a CPU: an answer that takes
two minutes is worse than a slightly plainer one in fifteen seconds. Try a few real questions on
the chat page before deciding.

## Security notes

* Ollama listens on `127.0.0.1` only. `configure-ollama.sh` refuses `0.0.0.0`, and `check-ai.sh`
  fails if Ollama is reachable on another address.
* Never open port 11434 in a firewall or Cloudflare Tunnel. The tunnel should point at the
  **ASP.NET backend**, which requires sign-in and decides what the model can see.
* The model never touches the database. It can only call a fixed list of read-only tools for the
  signed-in user, and propose two changes (add a monthly goal, create a wishlist) that the user must
  confirm with a button.

### Backend on another machine

If the backend runs somewhere other than the OptiPlex, Ollama has to listen on the LAN:

```bash
sudo OLLAMA_BIND=192.168.1.50:11434 ./deployment/ollama/configure-ollama.sh
sudo ufw allow from <backend-ip> to any port 11434 proto tcp   # only the backend machine
```

and set `"Ollama": { "BaseUrl": "http://192.168.1.50:11434" }` in the backend. Ollama has no
authentication, so the firewall rule is what protects it.

## Troubleshooting

| Symptom | What to try |
|---|---|
| Chat says "temporarily unavailable" | `./deployment/ollama/check-ai.sh`. Is the service running (`sudo systemctl status ollama`)? Is `Ollama:BaseUrl` right? |
| Chat says "being set up" / status shows `modelAvailable: false` | The model named in `Ollama:Model` isn't downloaded: `./deployment/ollama/install-model.sh <that name>`. Names must match exactly (`qwen2.5:3b`, not `qwen2.5`). |
| Chat says "took too long" | First answer after idle includes loading the model. Raise `Ollama:TimeoutSeconds`, raise `KeepAlive` (e.g. `"30m"`) so it stays loaded, or use a smaller model. |
| Answers ignore the user's data or invent numbers | The model isn't calling tools well. Try `qwen2.5:3b` or a larger model; keep `Temperature` low. |
| Out of memory / service keeps restarting | `sudo journalctl -u ollama -n 100`. Use a smaller model; check `free -h`. |
| `check-ai.sh` says Ollama listens publicly | `sudo ./deployment/ollama/configure-ollama.sh`, then check for other files in `/etc/systemd/system/ollama.service.d/` that set `OLLAMA_HOST`. |
| Need logs from the backend side | The backend logs each AI request (user id, conversation id, tools used, time taken), never message text or financial data. |
| Want the old behaviour back | Set `"Ai": { "Provider": "Mock" }` and restart the backend. |

Useful commands: `ollama list`, `ollama ps` (what's loaded in memory), `sudo systemctl restart ollama`,
`sudo journalctl -u ollama -f`.
