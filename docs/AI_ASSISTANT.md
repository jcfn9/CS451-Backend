# AI assistant: how it works

The assistant lives inside the existing ASP.NET backend. The React chat page (`/ai-chat`) talks
only to `/api/ai/...`; the backend talks to the AI model server. For installing Ollama on the
OptiPlex, see [`deployment/ollama/README.md`](../deployment/ollama/README.md).

```
React /ai-chat ─► AiController ─► AiOrchestrator ─┬─► IAiProvider ─► Ollama (or MockAiProvider)
  (JWT sign-in)    rate limit,      prompt, history, │
                   input checks     tool loop        ├─► AiToolRegistry ─► FinancialContextService ─► FinancialReportingService ─► SQLite
                                                     │    (allowlist,        (dollars, no ids)         (existing, unchanged)
                                                     │     arg checks)
                                                     │                   └► AiActionService (proposals; run only on Confirm)
                                                     └─► AiConversationService ─► AI_Conversations / AI_Messages
```

## Files

| Path | Purpose |
|---|---|
| `Controllers/AiController.cs` | HTTP endpoints below. |
| `Services/AI/AiOrchestrator.cs` | One user message → system prompt + recent history → model → tools → answer. Caps tool calls, cleans the reply, saves it. |
| `Services/AI/IAiProvider.cs`, `OllamaAiProvider.cs`, `MockAiProvider.cs` | Provider abstraction. Ollama via `/api/chat` (streaming, tools, JSON format) and `/api/tags` (status). Mock is deterministic and needs nothing installed. |
| `Services/AI/FinancialContextService.cs` | Typed, user-scoped summaries built on the existing `FinancialReportingService`. All math is done here, in C#. |
| `Services/AI/AiToolRegistry.cs` | The allowlist of tools, their JSON schemas, and argument validation. |
| `Services/AI/AiActionService.cs` | Changes the model proposes, held for 15 minutes until the owner confirms or cancels. |
| `Services/AI/AiCapabilityRegistry.cs` | What the website can do and on which page, for "how do I…" questions. Update it when features change. |
| `Services/AI/AiPromptService.cs` | System prompt (versioned), history-summary prompt, suggested questions. |
| `Services/AI/AiConversationService.cs` | Conversation storage, always filtered by the signed-in user. |
| `Services/AI/AiOptions.cs`, `AiServiceCollectionExtensions.cs` | Settings and DI registration (`builder.Services.AddAiAssistant(...)`). |
| `Data/AiSchemaInitializer.cs` | Creates `AI_Conversations` and `AI_Messages` at startup if missing (`CREATE TABLE IF NOT EXISTS` only). |

## Tools the model can call

| Tool | Returns |
|---|---|
| `get_financial_summary` (month?) | Budget totals, emergency fund, counts, month activity, last 6 months, the same insights the Financial Summary page shows. |
| `get_budget_status` | Each recurring income/expense line, totals, remaining, savings targets, deficit flags. |
| `get_recurring_expenses` | Expenses largest first with % of income and % of expenses. |
| `get_savings_goals` | Emergency fund progress, monthly goal amounts, wishlists with item counts. |
| `get_transaction_history` (month?, limit?) | Up to 50 transactions (date + amount) with count/total/average/largest/smallest. |
| `compare_monthly_activity` (first_month, second_month) | Totals, counts, difference and % change. |
| `get_available_website_features` | The capability registry. |
| `create_monthly_goal` (amount_dollars) | **Proposal only.** Saved when the user presses Confirm. |
| `create_wishlist` (name) | **Proposal only.** Same eligibility rule as the Accounts page. |

Every tool gets the user id from the JWT, never from the model; unknown tools and unknown or
invalid arguments are refused with an explanation the model can act on.

To add a tool: add a `Tool(...)` entry in `AiToolRegistry.BuildTools()`, add the data method to
`FinancialContextService` (or an action type to `AiActionService` for a write), list it in
`AiCapabilityRegistry`, and add a label in the frontend's `TOOL_LABELS` (`src/pages/AIChat.js`).

## Endpoints (all require the normal `Authorization: Bearer <jwt>`)

| Method & path | Body / result |
|---|---|
| `GET /api/ai/status` | `{ enabled, available, provider, model, modelAvailable, isMock, message, suggestedQuestions[] }` |
| `GET /api/ai/capabilities` | `[{ name, description, page, readOnly, requiresConfirmation, availableInChat }]` |
| `POST /api/ai/chat` | `{ message, conversationId? }` → `{ conversationId, conversationTitle, message: { messageId, role, content, createdAt }, pendingActions[], toolsUsed[] }`. 503/504 with `{ message }` if the AI is down or slow. |
| `POST /api/ai/chat/stream` | Same body. Server-Sent Events: `conversation`, `tool`, `delta`, `action`, then `done` (same JSON as `/chat`) or `error` `{ code, message }`. |
| `GET /api/ai/conversations` | `[{ conversationId, title, createdAt, updatedAt }]`, newest first. |
| `GET /api/ai/conversations/{id}` | Conversation with `messages[]`. 404 if it isn't yours. |
| `DELETE /api/ai/conversations/{id}` | 204, or 404 if it isn't yours. |
| `POST /api/ai/actions/{actionId}/confirm` | Runs the proposed change. 200 `{ status: "completed", message }`, 422 if the site's rules reject it, 404 if expired/not yours. |
| `POST /api/ai/actions/{actionId}/cancel` | Discards it. |

Example:

```http
POST /api/ai/chat
Authorization: Bearer eyJ...
Content-Type: application/json

{ "message": "How close am I to my emergency savings goal?" }
```

`POST /api/ai/chat`, `/chat/stream` and `/actions/.../confirm` share the per-user `ai-chat` rate limit
(`Ai:RequestsPerMinute`, default 20).

## Settings

`appsettings.json` → `"Ai"` and `"Ollama"` sections (see `deployment/ollama/appsettings.Production.example.json`).
`appsettings.Development.json` sets `"Ai": { "Provider": "Mock" }` so local development needs no AI server.

| Setting | Default | Meaning |
|---|---|---|
| `Ai:Provider` | `Ollama` (`Mock` in Development) | Which provider answers. |
| `Ai:MaxToolCallsPerRequest` | 4 | Tool calls per user message before the model must answer. |
| `Ai:HistoryMessageLimit` | 12 | Recent messages sent with each request. |
| `Ai:SummarizeOlderHistory` | false | Condense older messages into a stored summary instead of dropping them (one extra model call when it kicks in). |
| `Ai:MaxMessageLength` | 2000 | Longest accepted message. |
| `Ai:MaxConversationsPerUser` | 50 | Oldest conversations are deleted past this. |
| `Ai:PendingActionMinutes` | 15 | How long a proposal waits for Confirm. |
| `Ollama:BaseUrl` / `Model` / `TimeoutSeconds` / `KeepAlive` / `ContextLength` / `Temperature` / `Enabled` | `http://127.0.0.1:11434`, `qwen2.5:3b`, 180, `5m`, 8192, 0.3, true | Ollama connection and model. |

## Privacy and safety choices

* No financial data in the system prompt; the model fetches it through tools only when needed.
* Tool output leaves out internal ids, emails and wishlist links, and cleans user-typed names
  (length cap, control characters removed). The prompt tells the model that such text is data.
* Only user questions and final answers are stored; tool results (raw financial data) are not.
* Logs record user id, conversation id, provider, tools used and timing, never message text or amounts.
* `<think>…</think>` reasoning blocks are stripped and replies are capped at 8,000 characters.
* The Mock provider can simulate failures: include `[mock:unavailable]`, `[mock:timeout]` or
  `[mock:model-missing]` in a message.

## Tests

`tests/Backend.Tests` (xUnit): Ollama client against a fake HTTP handler (requests, tool calls,
streaming, model missing, connection refused, timeout, cancellation, status), provider selection,
mock behaviour, prompt rules, tool allowlist/argument validation/user scoping, the orchestrator's
tool loop, and full HTTP tests against a temporary SQLite database (sign-in required, conversation
isolation between users, confirm/cancel, streaming, friendly errors, site still up when Ollama is down).

```bash
dotnet test tests/Backend.Tests
```
