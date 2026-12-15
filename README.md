# Hestia backend

Hestia is a personal "everything app" for the home lab. This repository holds its backend:
one ASP.NET Core host, `Hestia.Api`, with all Hestia modules inside it (a modular monolith).

- The host signs users in (see [Sign-in](docs/sign-in.md)).
- Each module (Finance, Documents, Tasks, People, Journal, Home, and others) lives in the host.
- Finance was a separate service (PersonalFinanceInsightsBackend). It is now the Finance module (see [Finance](docs/finance.md)).
- Modules send events to each other in process (see [Events](docs/events.md)). There is no message broker.
- Clients reach the host only through Tailscale HTTPS and the frontend's nginx. Nothing is open to the internet.

.NET 10, EF Core, PostgreSQL.

## Layout

```
src/
  Hestia.Api/                       host: composition root, health checks, event setup
  Hestia.Platform/                  shared kernel: base entity, paging, exceptions, error handler,
                                    health check, forwarded headers, IModule, module database setup
  Hestia.Contracts/                 the base contract of all events (IIntegrationEvent)
  Modules/
    Alerts/                         the "Needs attention" list of all modules: rules, store, /api/alerts (T15)
    Finance/                        money: accounts, transactions, imports, rules, budgets, reports (docs/finance.md)
    Documents/                      documents: files on a volume, OCR, full-text search, expiry, links (T11)
    Home/                           rooms and the home inventory: values, warranties, links, CSV export (T22)
    Journal/                        one journal entry per day
    Timeline/                       the entries of all modules, day by day: /api/timeline (T16)
    Search/                         one search across all modules: /api/search (T17)
    Inbox/                          quick notes to sort later
    Calendar/                       events from calendar files (ICS)
    People/                         people: contacts, reach-out reminders, birthdays, gift ideas, loans, links (T20)
    Subscriptions/                  the recurring payments that Finance finds: track or ignore, renewal reminders
    Identity/                       sign-in: users, sessions, the read-only token, /api/Auth (T03)
    Tasks/                          to-dos and repeated home tasks: due dates, completions, links, alerts (T19)
    Today/                          the Today screen: /api/today, the cards of all modules (T08)
    Sample/
      Hestia.Modules.Sample/            internal: Domain, Application, Infrastructure, Endpoints
      Hestia.Modules.Sample.Contracts/  public: DTOs, events, query interfaces
tests/
  Hestia.Testing/                   shared test setup: test database, host factory (not a test project)
  Hestia.Architecture.Tests/        the module rules
  Hestia.Platform.Tests/
  Hestia.Api.Tests/
  Hestia.Modules.<Name>.Tests/      one test project per module
                                    (Documents has small sample files in Samples/ for the upload and OCR tests)
tools/
  Finance.Cli/                      charts and an Excel report from statement files (docs/finance.md)
```

Package versions are in `Directory.Packages.props`. Shared build settings (net10.0, nullable,
warnings as errors) are in `Directory.Build.props`.

## Modules

A module is two projects:

| Project | Contents | Can reference |
| --- | --- | --- |
| `Hestia.Modules.<Name>` | Internal: domain, application, infrastructure (DbContext, migrations), endpoints, the `IModule` class | `Hestia.Platform`, `Hestia.Contracts`, any `.Contracts` project |
| `Hestia.Modules.<Name>.Contracts` | Public: DTOs, events, query interfaces | `Hestia.Platform`, `Hestia.Contracts` |

The rules:

- A module never references the internal project of another module. It uses the other module's `.Contracts`.
- Each module has its own `DbContext` (a `ModuleDbContext`) and its own schema: the lower-case module name.
  The migration history of a module is in its schema too. No module reads another module's tables.
- Each module registers itself with one call (`services.AddSampleModule(config)`, `app.MapSampleModule()`),
  and has one `IModule` class that makes these calls.
- Each module maps its endpoints under its own prefix, for example `/api/sample`. (One exception: the Identity module
  keeps the finance sign-in path `/api/Auth`, so the clients do not change.)
- Every endpoint needs a signed-in user by default (see [Sign-in](docs/sign-in.md)). A module does nothing for this.
- A module reads finance data only through `IFinanceQueries` (see [Finance](docs/finance.md)).

The host finds the modules when it starts: each `Hestia.Modules.<Name>.dll` next to it (see `ModuleLoader`).
The host project references each module project, so the build puts the module there.

`tests/Hestia.Architecture.Tests` enforces the rules in CI. It checks the project references in the `.csproj`
files, and the references in the built assemblies. It also checks the schema of each `DbContext`.

To add a module, follow [docs/new-module.md](docs/new-module.md).

## Run locally

You need the .NET 10 SDK and a PostgreSQL server on `localhost:5432` (user and password `postgres`,
as in `appsettings.Development.json`). In Development, the host applies the migrations when it starts.
It also makes the account `dev` with the password `development-only`.

**Time zone (T85).** One setting decides which day it is for all modules: `Hestia:TimeZone` (IANA, for example
`America/Edmonton`; appsettings: `America/Toronto`; Docker: `TZ` in `.env`). A module setting (`Finance:TimeZone`, `Today:TimeZone`, `Alerts:TimeZone`, `Tasks:TimeZone`,
`Home:TimeZone`, `People:TimeZone`) still works as an override; the host logs the zone at start and a warning for each override that
differs.

```bash
dotnet run --project src/Hestia.Api        # http://localhost:5097
curl http://localhost:5097/health/ready
curl -c cookies -H 'Content-Type: application/json' -d '{"username":"dev","password":"development-only"}' \
  http://localhost:5097/api/Auth/login
curl -b cookies http://localhost:5097/api/sample/items
```

Endpoints now:

| Endpoint | Description |
| --- | --- |
| `GET /health/live` | The process answers. No sign-in. |
| `GET /health/ready` | The host can serve requests: each module can connect to its database, and the host can write to the documents folder (`documents-storage`, T59). JSON with the status of each check (see [Health checks](#health-checks)). No sign-in. |
| `POST /api/Auth/login`, `logout`, `change-password`, `sign-out-others`, `GET /api/Auth/me` | Identity module: sign-in (see [Sign-in](docs/sign-in.md)). |
| `GET /api/sample/items?page=1&pageSize=20` | Sample module: a page of items. |
| `POST /api/sample/items` | Sample module: make an item, `{ "name": "Kettle" }`. |
| `GET /api/sample/activity` | Sample module: what its event consumer saw since the host started (`itemsCreated`, `lastItemName`). |
| `/api/documents/...` | Documents module: upload, list and search, download, links (see [Documents](docs/documents.md)). |
| `GET /api/today`, `GET /api/alerts` | The Today screen (see [Today](docs/today.md)), and the open "Needs attention" items (see [Alerts](docs/alerts.md)). |
| `/api/Accounts`, `/api/Transaction`, and the other finance paths | Finance module (see [Finance](docs/finance.md)). |

All endpoints except the sign-in and the health checks need a signed-in user.

### Health checks

`/health/live` runs no checks: the process answers 200. Docker uses it, so a database outage does not
restart the container.

`/health/ready` runs the readiness checks (tag `HealthTags.Ready`) and answers JSON (T64):

```json
{"status":"Unhealthy","checks":[{"name":"database","status":"Healthy"},{"name":"documents-storage","status":"Unhealthy"}]}
```

- `status` is the worst status of all checks: `Healthy`, `Degraded`, or `Unhealthy`. The checks are in name order.
- The status code: 200 for `Healthy` and `Degraded`, 503 for `Unhealthy`.
- The endpoint is open (no sign-in), so the answer has only the names and the statuses: no descriptions, exception
  messages, addresses, or paths. The log of the host has the reason: `docker compose logs hestia-api | grep -i "health check"`.

| Check | Unhealthy when |
| --- | --- |
| `database` | A module cannot connect to the database. |
| `documents-storage` | The documents folder is missing, or the host cannot write to it (T59). |

```bash
curl -s http://localhost:5097/health/ready | jq -r '.checks[] | select(.status != "Healthy") | "\(.name): \(.status)"'
```

## Documentation

The details are in `docs/`. Each file describes one topic.

| Topic | File |
| --- | --- |
| Sign-in, sessions, the read-only token, the account import | [docs/sign-in.md](docs/sign-in.md) |
| Events between modules, the outbox, retries, event health, system alerts | [docs/events.md](docs/events.md) |
| The OpenAPI document (`docs/openapi/hestia.json`) | [docs/api-document.md](docs/api-document.md) |
| Tests and the CI checks | [docs/testing.md](docs/testing.md) |
| Migrations | [docs/migrations.md](docs/migrations.md) |
| Docker, deployment, backups | [docs/deployment.md](docs/deployment.md) |
| How to add a module | [docs/new-module.md](docs/new-module.md) |

| Module | File |
| --- | --- |
| Finance (and the one-time move of the old finance data) | [docs/finance.md](docs/finance.md) |
| Today | [docs/today.md](docs/today.md) |
| Alerts | [docs/alerts.md](docs/alerts.md) |
| Documents | [docs/documents.md](docs/documents.md) |
| Tasks | [docs/tasks.md](docs/tasks.md) |
| Home | [docs/home.md](docs/home.md) |
| People | [docs/people.md](docs/people.md) |
| Journal | [docs/journal.md](docs/journal.md) |
| Timeline | [docs/timeline.md](docs/timeline.md) |
| Search | [docs/search.md](docs/search.md) |
| Inbox | [docs/inbox.md](docs/inbox.md) |
| Calendar | [docs/calendar.md](docs/calendar.md) |
| Subscriptions | [docs/subscriptions.md](docs/subscriptions.md) |

## Test

```bash
dotnet test                                     # in-memory database (fast)
HESTIA_TEST_POSTGRES=container dotnet test      # PostgreSQL in Docker (Testcontainers)
```

See [docs/testing.md](docs/testing.md) for the test setup and the checks that CI runs.
