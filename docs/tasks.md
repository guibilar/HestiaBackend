# Tasks

The Tasks module (T19, schema `tasks`) keeps to-dos and repeated home tasks, for example "Water the plants, every 4
days" or "Smoke detector batteries, every 12 months". A task has a title, notes, a due date (optional), tags, a manual
order inside a day, an optional repeat, completions, and links (to documents and finance transactions).

**Endpoints** (prefix `/api/tasks`; a read-only user can call the GET endpoints only):

| Endpoint | Description |
| --- | --- |
| `POST /` | A new task, JSON: `title` (required, at most 200 characters), `notes`, `dueOn` (`yyyy-MM-dd`), `tags`, `sortOrder`, `repeat` (`{ "every": 4, "unit": "Days", "mode": "FromCompletion" }`), `links` (`[{ "kind": "Documents.Document", "targetId": "<id>" }]`). Answers 201. |
| `GET /?status=&tag=&due=&q=&page=1&pageSize=20` | A page of tasks: by due date (tasks without one last), then `sortOrder`, then the oldest first; with `status=Done`, the last done first (T86). `status`: `Open` or `Done`. `due`: `today`, `overdue` (open and due before today), `upcoming` (the next 7 days after today), `later` (after those days, T86), `none` (no due date). `q`: words in the title, the notes, or the tags. |
| `GET /{id}` | One task, with its last 10 completions (newest first). |
| `PUT /{id}` | New details (all of them, JSON, as for `POST /` without `links`). The status, the completions, and the links stay. |
| `DELETE /{id}` | Deletes the task, its completions, and its links. |
| `POST /{id}/done` | Done. 409 when the task is done already. |
| `POST /{id}/undo` | Undoes the last done. 409 when there is nothing to undo. |
| `GET /open-with-link?kind=` | The open tasks with at least one link of a kind (for example `Money.Gic`), with their links. |
| `POST /{id}/links`, `DELETE /{id}/links/{linkId}` | A link, `{ "kind": "Documents.Document", "targetId": "<document id>" }` or `Money.Transaction`. |
| `GET /by-link?kind=Documents.Document&id=<document id>` | The tasks of one thing. |
| `GET /summary` | The counts of open tasks: `dueToday`, `overdue`, `upcoming` (7 days), with `date`. For the badges. |
| `GET /tags` | The tags in use, by name, with `count` (open and done tasks, T86). For a tag filter. |

```bash
curl -b cookies -H 'Content-Type: application/json' \
  -d '{"title":"Water the plants","repeat":{"every":4,"unit":"Days","mode":"FromCompletion"}}' http://localhost:5097/api/tasks
curl -b cookies -X POST http://localhost:5097/api/tasks/<id>/done
curl -b cookies 'http://localhost:5097/api/tasks?due=overdue'
```

**Days.** "Today", "overdue", and the day a task was done are in the shared time zone `Hestia:TimeZone` (Docker: from
`TZ`). There are no times of day.

**Done and repeat.**

- A task without a repeat: done sets `status` `Done` and `doneAt`.
- A repeated task always has a due date (without one, it is due today). Done keeps it `Open` and moves `dueOn`:
  - `FromDueDate` (the default): a fixed schedule from the due date, for example the 1st of each month. A task that is
    done late moves to the first date of the schedule after the day it was done, so it is not overdue again at once.
    Done early keeps the schedule.
  - `FromCompletion`: from the day it was done, for example "water the plants 4 days after the last time".
  - Months and years keep the day of the month: Jan 31 + 1 month is Feb 28 (Feb 29 in a leap year), and the next month
    is Mar 31 again. Feb 29 every year is Feb 28 in the other years.
- Each done adds a completion (the time, and the due date that was done), so the clients can show "last done"
  (`lastDoneAt`) and the history.
- Undo removes the last completion: a done task is open again, and a repeated task gets back the due date of that
  completion. Undo again removes the one before.

**Links.** As in Documents: a kind and an id, both text. `Documents.Document` is checked with the Documents module
(`IDocumentQueries`); `Money.Transaction` and `Money.Gic` (a GIC, for example
"Renew or cash out the EQ Bank GIC") are checked with `IFinanceQueries`; such a link stays when its target is deleted. When a
document is deleted, the consumer `DocumentDeletedConsumer` removes its links (with the inbox); the tasks stay.
`Home.Item` (T22) is checked with the Home module (`IHomeQueries`): a task with this link is maintenance of the item.
When an item is deleted, `TaskItemLinksConsumer` removes its links (with the inbox). `People.Person` (T93) is checked
with the People module (`IPeopleQueries`), for example "Call Marco"; `TaskPersonLinksConsumer` removes the links when
the person is deleted.

**Events (durable, T38).** `TaskCreated`, `TaskChanged` (`Change`: `Details` or `Links`), `TaskCompleted` (with the due
date that was done and, for a repeated task, `NextDueOn`), `TaskReopened`, and `TaskDeleted`, in
`Hestia.Modules.Tasks.Contracts`. Other modules read more with `ITaskQueries` (`FindAsync`, `ListByLinkAsync`).

**Today and alerts.**

- Tile `tasks.due-today` ("Tasks"): the count of open tasks due today, with the overdue count as `{overdue}` in the
  text (severity Warning when there are overdue tasks). Link `/tasks`.
- Alerts (source `Tasks.Due`): `tasks.overdue.<id>` (Warning, link `/tasks/<id>`) for each open task with a due date
  before today, with the title, the due date, and the days late. With more than 5 overdue tasks
  (`Tasks:MaxOverdueAlerts`), one alert `tasks.overdue-many` ("7 tasks are overdue", link `/tasks?due=overdue`) takes
  their place. After each task event, `TaskAlertsConsumer` asks for a check, so done, a new due date, and a delete
  resolve the alert at once. A task that becomes overdue because time passes gets its alert at the next check of the
  Alerts module (every 15 minutes).

| Setting (`Tasks` section) | Default | Description |
| --- | --- | --- |
| `TimeZone` | (shared) | An override of `Hestia:TimeZone`. Leave it empty. |
| `UpcomingDays` | `7` | The days after today that `due=upcoming` and the summary count (`due=later` is after them). |
| `MaxOverdueAlerts` | `5` | The most overdue tasks with an alert each. |

**Backups.** The `tasks` schema is in the Hestia database, so the backup job (T24) dumps it with the other modules. The
CI backup check restores a task with its completion (`docker/ci/backup-restore-check.sh`).
