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
    45 days, transactions that no rule sorts, GICs that mature in 30 days or fewer, and GICs of one issuer and plan above the CDIC limit. The web and the Android app
    show these alerts and have no rules of their own.
  - `Documents.Expiry` and `Documents.Files`, in the Documents module (see [Documents](documents.md)).
  - `System.Health`, in the host (`Hestia.Api/Events/SystemHealthAlerts.cs`, T80; see [System alerts](events.md#system-alerts-t80)).
- **The store.** One row per alert. The key is the Today card id (for example `money.budget-over.<budget id>`), so the
  same condition has one open alert. A check that finds a new key raises an alert; a known key with a new text, value,
  or severity is updated (`updatedAt`); an open key that the check covers but did not find is resolved (`resolvedAt`).
  When the condition comes back, it is a new alert with a new `alertId`. A report that does not load covers nothing,
  so its alerts stay as they are. Resolved alerts stay for `Alerts:KeepResolvedDays`, then the timer deletes them.
- **Dismiss.** `POST /api/alerts/{alertId}/dismiss` hides one alert: Today, `GET /api/alerts`, and the push leave it out
  (`dismissedAt` in the store). `DELETE` on the same path takes it back. The alert stays open in the store, so the next
  check does not raise it again. It comes back as a new alert when there is news: it is more severe, its `count` is
  higher, or a day in its values is another one (the next renewal, the next price change). A value that only moves with
  time (`days`, the percentage of a budget) is no news. When the condition ends, the alert is resolved as usual, and it
  is a new alert the next time. A Today card has its `alertId`, so the clients can dismiss it there.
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
| `CheckInterval` | `00:15:00` | How often the host checks all rules without a request. |
| `RefreshWait` | `00:00:10` | How long a request for fresh alerts waits for the check. Keep it under `Today:ProviderTimeout`. |
| `KeepResolvedDays` | `30` | How long a resolved alert stays in the table. |

## Push notifications (ntfy)

The host can send each new alert to a phone through [ntfy](https://ntfy.sh) (a server that you run, or ntfy.sh). The
phone gets the alert in the ntfy app, also when no Hestia client is open. Off by default.

- `PushWorker` looks every `Alerts:Push:Interval` (1 minute) for open alerts that it did not send yet, at
  `MinSeverity` or more (default `Warning`: `Warning` and `Bad`), raised in the last `MaxAge` (1 day). It sends at most
  20 in one pass, and marks each one sent (`notifiedAt`). An alert is sent once: an update does not send it again; when
  it comes back after a resolve, it is a new alert, so it is sent again.
- The message has the alert title and text. Amounts show as `•••` unless `ShowAmounts` is `true`: the text goes
  through the ntfy server and the phone's lock screen. A tap opens `AppUrl` + the alert link, when `AppUrl` is set.
- When ntfy does not answer, the alert stays unsent, and the next pass tries again (until `MaxAge`).
- The alerts that were open before the first start with push are marked sent, so the first start sends nothing old.
- `POST /api/alerts/push/test` sends a test message: 204 when ntfy took it, 400 when push is off or ntfy refused it.

Set a topic that nobody can guess (anyone who knows a topic on ntfy.sh can read it), or use a server with an access
token (`Token`), then subscribe to the topic in the ntfy app.

| Setting (`Alerts:Push` section) | Docker (`.env`) | Default | Description |
| --- | --- | --- | --- |
| `Enabled` | `ALERTS_PUSH_ENABLED` | `false` | `true` sends the alerts. |
| `Server` | `ALERTS_PUSH_SERVER` | (Docker: `https://ntfy.sh`) | The ntfy server (https, or http on a private network). |
| `Topic` | `ALERTS_PUSH_TOPIC` | | 1 to 64 letters, digits, `-`, or `_`. Required when push is on. |
| `Token` | `ALERTS_PUSH_TOKEN` | | Optional. An ntfy access token (`Authorization: Bearer`). |
| `MinSeverity` | `ALERTS_PUSH_MIN_SEVERITY` | `Warning` | `Warning` or `Bad`. |
| `ShowAmounts` | `ALERTS_PUSH_SHOW_AMOUNTS` | `false` | `true` puts the amounts in the message. |
| `AppUrl` | `ALERTS_PUSH_APP_URL` | | Optional. The web app address, for the tap action (for example `https://hestia.example`). |
| `Interval` | | `00:01:00` | How often the worker looks for alerts to send. |
| `MaxAge` | | `1.00:00:00` | An alert older than this is not sent (for example after a long stop of the host). |
