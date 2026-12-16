# Subscriptions

The **Subscriptions** module (`src/Modules/Subscriptions/`, schema `subscriptions`) works on top of the recurring
payments that Finance finds in the spending (`GET /api/Reports/recurring`, read through
`IFinanceQueries.GetRecurringAsync`). Finance finds the payments again at each read; this module keeps only what the user
decided about each one:

- **New**: Finance found it, and the user did not look at it yet.
- **Tracked**: a subscription that the user follows. Its charges are on the Calendar (and so in the calendar feed), and
  it can have a reminder before each charge.
- **Ignored**: not a subscription (for example a transfer to savings, or the rent). It stays out of the totals and the
  alerts.

A tracked payment can also have a name (`Netflix` in place of `NETFLIX.COM`), a reminder (`remindDaysBefore`), and notes
(for example how to cancel it).

**The id of a payment.** No copy of the payments is kept, so the id is a hash of what stays the same from one read to the
next: the merchant (trimmed, upper case) and the cadence. A new price keeps the id. When two payments have the same
merchant and cadence (two plans at the same store), the amount is added to tell them apart; a new price of one of them
then makes it New again. The text of the key is in the table (`Key`), to read in the database.

**Alerts** (source `Subscriptions.Renewals`, after Inbox), each opening `/subscriptions`:

| Key | Severity | When |
| --- | --- | --- |
| `subscriptions.renewal.<id>` | Warning | A tracked subscription that is not stopped, with a reminder, whose next charge is today or in the next `remindDaysBefore` days. Text: `{name} renews on {date}: {amount}`. |
| `subscriptions.new` | Neutral | Recurring payments that are New and not stopped. Text: `{count} new recurring payments to review`. |

With push on (see [Alerts](alerts.md#push-notifications-ntfy)), a renewal alert goes to the phone; the review alert is
Neutral, so it does not.

**Calendar.** Each charge of a tracked subscription that is not stopped, from its next charge on, at its cadence (kind
`subscription-charge`, title `<name> renews`). No amount is shown: the calendar feed goes to other apps.

**Endpoints** (prefix `/api/subscriptions`; a read-only user can call the GET endpoint only):

| Endpoint | Description |
| --- | --- |
| `GET /` | `{ items, trackedMonthly, trackedYearly, newCount }`. The New ones first, then the Tracked ones, then the Ignored ones; the stopped ones last in each group; then the most expensive a year first. Each item has the fields of the Finance payment (`merchant`, `cadence`, `amount`, `variableAmount`, `lastDate`, `nextDate`, `monthlyCost`, `yearlyCost`, `paymentStatus`, `category` with `id`, `name` and `color`, `priceChange`) and the decision (`decision`, `name`, `remindDaysBefore`, `notes`). |
| `PUT /{id}` | `{ "decision": "Tracked", "name": "Netflix", "remindDaysBefore": 3, "notes": "..." }`. `decision` is `Tracked` or `Ignored`; `remindDaysBefore` 0 to 60 or null; `name` at most 100 characters; `notes` at most 1000. 404 when Finance does not find the payment now. |
| `DELETE /{id}` | Removes the decision: the payment is New again. 204, also when there was no decision. |

The module has no settings. The day of the alerts is the day of the Alerts module (`Hestia:TimeZone`).
