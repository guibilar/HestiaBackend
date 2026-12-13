# Alerts

The Alerts module (T15, schema `alerts`) owns the "Needs attention" list of all modules. Today shows it, and the clients
can poll it (`GET /api/alerts`, for example for Android notifications later). The list is most severe first;
`GET /api/alerts?order=module` gives the Today order (module order, then the order of each module's rules; T74).

```
module rules (IAlertSource) ──check──> alert store (raise, update, resolve) ──> Today, GET /api/alerts
        ^ timer, refresh, finance events, module events
```

- **Sources.** Each module adds its rules as an `IAlertSource` (`Hestia.Modules.Alerts.Contracts`). A check returns the
  alerts that hold now, and the key prefixes that it looked at completely (`Covered`). Four sources now:
  - `Money.Finance`, in this module. It reads six finance reports with `IFinanceQueries`: budgets over their limit, no
    statement import for more than 7 days, accounts whose statements stop before last month, price changes of the last
    45 days, transactions that no rule sorts, GICs that mature in 30 days or fewer, and GICs of one issuer and plan above the CDIC limit. The rules are the same as the web dashboard (`attention.ts`) and the
    Android app (`core/logic/Attention.kt`). They were in the Today module until T15.
  - `Documents.Expiry` and `Documents.Files`, in the Documents module (see [Documents](documents.md)).
  - `System.Health`, in the host (`Hestia.Api/Events/SystemHealthAlerts.cs`, T80; see [System alerts](events.md#system-alerts-t80)).
- **The store.** One row per alert. The key is the Today card id (for example `money.budget-over.<budget id>`), so the
  same condition has one open alert. A check that finds a new key raises an alert; a known key with a new text, value,
  or severity is updated (`updatedAt`); an open key that the check covers but did not find is resolved (`resolvedAt`).
  When the condition comes back, it is a new alert with a new `alertId`. A report that does not load covers nothing,
  so its alerts stay as they are. Resolved alerts stay for `Alerts:KeepResolvedDays`, then the timer deletes them.
- **When the rules run.** Always in the background (`AlertsWorker`), never in the request of a user:
  - every `Alerts:CheckInterval` (15 minutes): for rules without an event, for example a document that starts to expire;
  - when Today or `GET /api/alerts` asks with `refresh=true`, or when a source has no complete check since the host
    started (for example the first request after a start). The request waits at most `Alerts:RefreshWait`, then gets
    the stored alerts;
  - after each finance event (`FinanceAlertsConsumer`). Several events before the check starts give one check.
    `BudgetLimitReached` at 100 % also raises its alert at once, from the event (with the inbox, T36);
  - after a module event, when the module asks for it (`IAlertChecks.CheckAsync`, for example `DocumentAlertsConsumer`).
- **`GET /api/alerts?refresh=false`** answers `{ checkedAt, modules, alerts }`. Each alert has the fields of a Today
  attention card (`id`, `module`, `type`, `kind`, `title`, `text`, `values`, `severity`, `link`), and `alertId`,
  `raisedAt`, and `updatedAt`. Most severe first, then newest first. A read-only user can call it (a GET).
- **Module status.** `Complete` when the last check of each source of the module was complete; `Partial` when a report
  did not load, or when the checks failed but the module has stored alerts (they can be old); `Failed` when no check
  worked since the host started and the module has no alerts.

| Setting (`Alerts` section) | Default | Description |
| --- | --- | --- |
| `TimeZone` | (shared) | An override of `Hestia:TimeZone`. Leave it empty. |
| `CheckInterval` | `00:15:00` | How often the host checks all rules without a request. |
| `RefreshWait` | `00:00:10` | How long a request for fresh alerts waits for the check. Keep it under `Today:ProviderTimeout`. |
| `KeepResolvedDays` | `30` | How long a resolved alert stays in the table. |
