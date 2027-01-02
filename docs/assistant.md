# Assistant: chat with a local model

`Hestia.Mcp` is a small tool server. It lets a chat model answer questions about the data in Hestia: money, tasks,
calendar, journal, home items, documents, people, and inbox. It is optional, and off by default.

```
chat client (for example Open WebUI) ──> local model
        │ tool calls (MCP, Streamable HTTP, HESTIA_MCP_TOKEN)
        └──> hestia-mcp ──> hestia-api (HTTP, HESTIA_READONLY_TOKEN)
```

It is a process of its own: it uses only the HTTP API, and a fault in it does not stop Hestia. It has no model in it.

## Start it

1. Make two different tokens: run `openssl rand -hex 32` two times.
2. Put them in `.env` as `HESTIA_READONLY_TOKEN` and `HESTIA_MCP_TOKEN`.
3. Run `docker compose --profile assistant up -d --build`.
4. Check it: `curl http://localhost:5098/health/live` answers `Healthy`.

`docker compose up` without the profile does not start it. The server does not start when a token is missing, is shorter
than 32 characters, or when both are the same (`docker compose logs hestia-mcp` gives the reason).

## Connect Open WebUI

Open WebUI needs a version with MCP support (0.6.31 or later), and a model with tool calls.

1. Put the Open WebUI container on the Docker network `hestia`.
2. In the admin settings, open the external tools, and add a server of the type **MCP (Streamable HTTP)**.
3. Set the URL to `http://hestia-mcp:8080/mcp`, and the authentication to **Bearer** with `HESTIA_MCP_TOKEN`.
4. For the model, set the function calling to **Native**, and turn the Hestia tools on.
5. Give the model a context of 32,000 tokens or more. One result can have about 24,000 characters.
6. Copy the text of `McpHost.Instructions` into the system prompt, if the client does not send the server's instructions.

Another MCP client works in the same way.

## Tools

| Tool | For |
| --- | --- |
| `today_overview` | The Today screen: what needs attention, the agenda, the key numbers. |
| `search` | Words in all modules. |
| `get_details` | One document, task, home item, or person. |
| `read_document` | The text of one document: the passages with some words, or part by part. |
| `spending_totals` | Spending and income for a period, a category, or a store. |
| `month_review` | The categories of a month or a year, against the one before. |
| `list_transactions` | Single transactions. |
| `finance_report` | Net worth, accounts, cash flow, budgets, forecast, subscriptions, and the GIC reports. |
| `savings_goals`, `savings_rates` | The savings goals with what is missing, and the entered bank rates. |
| `ladder_plan`, `next_step` | The GIC plan of a goal (with its `calculationId`), and what to buy with the next deposit. |
| `project_investment` | What an amount grows to at an assumed return, with a table per year. |
| `calculate` | An exact calculator for all other arithmetic. |
| `calendar`, `timeline` | What comes, and what happened. |
| `list_tasks`, `journal`, `home_items`, `people`, `documents`, `inbox` | The lists of the modules. |

- Hestia calculates all totals. The tools tell the model not to add up rows.
- A model estimates arithmetic, so it must use `calculate` and `project_investment`. They use decimal numbers, and round
  only the result. They do not read Hestia.
- Each result has `today`, because a model does not know the date. Periods such as `last_month` need no dates.
- Results have no empty values and no fields for the screens. Long texts and long results are cut, and say so.
- A search needs all words in the same row. An empty result has a hint for the next step, because a small model takes it
  as an answer. `read_document` looks for each word alone.
- An error is a text that the model can use, for example the names of the categories.

## Safety

- **It cannot change data.** The server sends only GET requests and three POST queries that only read
  (`HestiaClient.ReadQueries`). Hestia also refuses every change with the read-only token (see [Sign-in](sign-in.md)).
- **It can read everything**, also the journal and the finances. Everyone who can use the tools in the chat client can
  read it. Give the tools only to your own account in the chat client.
- **Use a local model.** With a model of a cloud service, the results go to that service.
- **Do not give the same chat tools for the internet** (web search, a browser, email). A document or an email can hold
  instructions for the model. Without such a tool, the model has no way to send your data out.
  A chat client can also load images from links in an answer: turn that off if the client has the setting.
- The port is open on the machine itself only (`127.0.0.1:5098`).
- The log has the tool names and the paths, not the results. An error in the log can hold a word of the question.

## Settings

| Setting | Docker (`.env`) | Default |
| --- | --- | --- |
| `Hestia:Url` | – (`http://hestia-api:8080`) | `http://localhost:5097` |
| `Hestia:ReadOnlyToken` | `HESTIA_READONLY_TOKEN` | – (required) |
| `Hestia:TimeZone` | `TZ` | `America/Toronto` |
| `Mcp:Token` | `HESTIA_MCP_TOKEN` | – (required) |

To add a tool, add a method to `FinanceTools`, `DailyTools`, or `CalculationTools` (`src/Hestia.Mcp/Tools`). Keep the number small: a local
model selects the right tool less often from a long list. `ToolTests` calls every tool against the real host.
