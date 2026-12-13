# Today

The Today module (T08) gives the Today screen of both clients all its cards in one answer: `GET /api/today`. The card
logic is in one place, here, and not in the web and Android clients.

- **Tiles.** Each module that shows tiles registers an `ITodayCardProvider` (`Hestia.Modules.Today.Contracts`). The
  Today module calls all providers at the same time, inside the request of the user. See [docs/new-module.md](new-module.md).
- **"Needs attention" items** come from the Alerts module (T15, see [Alerts](alerts.md)): Today reads the open alerts of
  all modules (`IAlertQueries`) at the same time as the tiles. The card ids, texts, values, and links did not change
  with T15, so the clients need no change.
- **"Your day" and "On this day" (T106).** `agenda` has the Calendar items (T103, `ICalendarQueries`) that touch today
  (whole days first, then by time) and the ones that start in the next 7 days (at most 8); `complete` is false when a
  module's items did not load, and `agenda` is null when the Calendar did not answer. `memories` has the journal entries
  of this day in earlier years (`IJournalQueries.OnThisDayAsync`). Both run in their own DI scope: their queries use the
  DbContexts of the modules that the tile providers use at the same time, and one DbContext cannot run two queries at once.
- **Finance (Money) comes first** (D11). Its tile provider is in the Today module.
  It reads six finance reports with `IFinanceQueries`, and never reads the finance
  database. The four tiles: spent this month (against a usual month by now, or against last month so far in January),
  left over this month, net worth and its change since last month, and budgets over their limit. The rules are the same
  as the web dashboard (`dashboard-stats.ts`). A fifth tile, the GICs (their value today, and the next one that
  matures), shows only when a GIC is held today (bought, and not paid out).
- **Links.** Each card can have a `link`, a client route (D11). The clients keep the query string and the fragment.

  | Card | Link |
  | --- | --- |
  | Net worth tile | `/money/net-worth` |
  | Budgets tile, budget over its limit | `/money/budgets` |
  | GICs tile | `/money/investments` |
  | No recent import | `/money/transactions#import` (Transactions, with the import open; T57) |
  | Statement to import (one account) | `/money/transactions?importAccount=<accountId>#import` (the import open, with that account selected; T63) |
  | Price change | `/money/subscriptions` |
  | Transactions that no rule sorts | `/money/rules#unsorted` |
  | Document that expires or expired | `/documents/<id>` |
- **Failures:** a provider that throws, or does not answer in `Today:ProviderTimeout`, gives no cards. Its module has
  the status `Failed`, and the answer is still 200. When one finance report does not load, its tile has no value and
  the text "Could not load this", and the module has the status `Partial`. The status of a module includes its alerts:
  `Complete` when the tiles and the last alert check are complete, `Failed` when both failed (then it has no cards),
  else `Partial`.
- **Cache:** a complete answer stays for `Today:CacheDuration` (30 seconds), for each user and scope.
  `GET /api/today?refresh=true` makes a new one (for pull to refresh), and also checks the alert rules first.
- **Formatting is the client's job.** A card text has placeholders, for example `{difference} under a usual month by
  now`, and the card's `values` give each one with its type (`Money`, `Count`, `Percent`, `Date`, `Text`). So the
  clients keep their own currency and date formats, and privacy mode hides the amounts.
- A read-only user can call it (a GET).

| Setting (`Today` section) | Default | Description |
| --- | --- | --- |
| `TimeZone` | (shared) | An override of `Hestia:TimeZone` (see [Run locally](../README.md#run-locally)). Leave it empty. |
| `CacheDuration` | `00:00:30` | How long a complete answer stays for a user. `00:00:00` turns the cache off. |
| `ProviderTimeout` | `00:00:15` | How long the host waits for one module's cards. |
