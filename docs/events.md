# Events

Decision D7, built in T04 with [Wolverine](https://wolverinefx.net) (MIT licence). There are two paths, both in process. A consumer gets
an event in the same way on both, and does not know which path it used.

```
module A ──RaiseEvent──> DbContext ──SaveChanges / commit──> post-commit dispatcher ──in process──> consumers
module B (durable) ──RaiseEvent──> DbContext ──same transaction──> outbox table in its schema ──outbox sender──> consumers
```

**Module events (in process).** A module raises an event on its own DbContext, and saves:

```csharp
db.Items.Add(item);
db.RaiseEvent(new SampleItemCreated(item.Id, item.Name, item.CreatedAt));
await db.SaveChangesAsync(cancellationToken);
```

The platform (`Hestia.Platform/Events/ModuleEventsInterceptor.cs`) publishes the event only after the change is committed:
after `SaveChanges`, or, in an explicit transaction, when the transaction commits. A failed save or a rollback publishes
nothing. This path is not durable: if the process stops between the commit and the publish, the event is lost.

**Durable module events (T38).** Every module with events uses them (T78; `DurableModuleEventsTests` checks it). Only
the Sample module (a template, not in the host) keeps the in-memory path above, to show it. A module opts in when it
registers its DbContext, and adds the outbox table to its model:

```csharp
services.AddModuleDbContext<DocumentsDbContext>(DocumentsDbContext.SchemaName, database => database.UseDurableEvents());
// In OnModelCreating:
modelBuilder.AddEventOutbox();   // the table "EventOutbox" in the module's schema; then add a migration
```

The module code does not change: it calls `RaiseEvent` and saves. The save writes each event as a row of the module's
outbox (`<schema>.EventOutbox`), in the same transaction as the change. A failed save or a rollback stores nothing.
After the commit, the host's outbox sender (`Hestia.Api/Events/ModuleOutbox.cs`) delivers each row to all consumers of
the event (Wolverine `InvokeAsync`), and deletes the row when they finished.

- **Never lost after the commit:** a stop before the send keeps the row, and the next start sends it.
- **At least once:** a stop after the delivery and before the delete sends the event again. The consumers are
  idempotent (the inbox, below), so the data changes once.
- **Failures:** a consumer that throws keeps the row. The sender tries again after `RetryDelay`, doubled after each
  failure (up to 10 minutes). After `MaxAttempts` failures, it stops and keeps the row with its last error
  (`LastError`), and logs an error. The readiness check `events-outbox` is then Degraded. To send the row again, run
  `retry-outbox` (see [Event health](#event-health-t37)).
- **Order:** the sender sends the rows of a module in the order of the saves. A failed row does not stop the next ones,
  so a consumer must not depend on the order.
- A commit wakes the sender at once. It also reads the outboxes every `PollInterval`.
- Only the event types of the modules' `.Contracts` projects can go to an outbox. Another type fails the save.
- Each module reads its outbox only with its own DbContext. Module code never uses the outbox rows (the architecture
  tests check this).
- The Sample module shows both modes: the setting `Sample:DurableEvents` (default `false`) turns on its outbox.

Wolverine's own EF Core outbox is not used: it needs Wolverine's message storage in the database, with its own schema,
and does not fit one outbox per module schema. It also does not work with the in-memory test database.

**Finance events.** The Finance module uses the durable path. Its events are in
`Hestia.Modules.Finance.Contracts` (`Events/FinanceEvents.cs`): `TransactionsImported`, `TransactionChanged`,
`BudgetLimitReached`, `BalanceRecorded`, and `SubscriptionPriceChanged`.

**A consumer** is a Wolverine handler in a module project: a public class whose name ends in `Consumer`, with a public
`Consume` method that takes the event first. Other parameters come from the service container. The host finds the
consumers in each module assembly. The template is `SampleItemCreatedConsumer`.

```csharp
public sealed class TransactionsImportedConsumer(ILogger<TransactionsImportedConsumer> logger)
{
    public void Consume(TransactionsImported message) => logger.LogInformation("{Added} new transactions", message.Added);
}
```

**Idempotent consumers (T36).** Each event has an `EventId` (`IIntegrationEvent`): a new GUID for each event, the same
on each delivery of that event. A consumer that changes data uses its module's event inbox, the table `EventInbox` in
the module's schema (event id, consumer name, handled at). `ModuleDbContext.TryReceiveAsync(eventId, consumer)` returns
false when the consumer handled the event already; else it adds the inbox row to the context, and the consumer's one
`SaveChangesAsync` commits the change and the row together. `SampleItemCreatedConsumer` is the template, and
`docs/new-module.md` (step 6) tells a module author what to do. Wolverine's own durable inbox is not used: it does not
cover the in-process module events, and its row is not in the same transaction as the module's change.

**Consumer retries (T52).** Without a policy, Wolverine 6 tries a message once, and the first failure moves it to the
error queue. The host sets this policy (`Hestia.Api/Events/HestiaEvents.cs`, `ConsumerRetries`):

- **A short database failure** (`DbUpdateException`, a transient PostgreSQL error, or the end of the EF Core execution
  strategy retries) gets 3 more tries in the same delivery, after 0.1 s, 0.5 s, and 2 s. This also covers two
  deliveries of one event at the same time: the save that fails on the inbox key tries again and finds the inbox row.
- **After the last try, and at once for all other errors** (a bug does not go away with a retry), Wolverine moves the
  message to the error queue and logs an error ("... was moved to the error queue"):
  - module events in memory (local queues): the host has no Wolverine message storage, so the message is dropped after
    the error log;
  - durable module events (the outbox sender, `InvokeAsync`): the sender gets the error, keeps the row, and tries again
    later (see above).
- A retry runs **all** consumers of the event again (Wolverine combines them in one handler), so each consumer that
  changes data uses the inbox. A test (`ConsumerInboxTests`) checks every consumer method in the modules: it calls
  `TryReceiveAsync`, gives an `AlertTrigger` to the Alerts module, or has `[ChangesNoData("why")]`.

Settings (section `Events`):

| Setting | Default | Description |
| --- | --- | --- |
| `LogAll` | `false` (`true` in Development) | A debug consumer logs every event with all its values. The host reads it for each event. Docker: `EVENTS_LOG_ALL`. |
| `Outbox:Enabled` | `true` | The outbox sender of durable module events. `false` keeps the events in their outbox (for tests and diagnostics). Read at start. |
| `Outbox:PollInterval` | `00:00:05` | How often the sender reads the outboxes without a commit signal. |
| `Outbox:RetryDelay` | `00:00:05` | The wait after the first failed delivery of an event. It doubles after each failure, up to 10 minutes (a longer value stays as it is). |
| `Outbox:MaxAttempts` | `10` | After this many failed deliveries, the sender keeps the row and stops. |
| `Outbox:WarnAfter` | `00:10:00` | The readiness check `events-outbox` is Degraded when an outbox row is older than this (T37). |

## Pre-generated handler code (T39)

Wolverine makes C# code for each event handler (all consumers of one event type). The host loads this code compiled
into `Hestia.Api` (`src/Hestia.Api/Internal/Generated`, Wolverine `TypeLoadMode.Auto`), so it does not compile a handler
with Roslyn at the first event of each type. A handler without pre-generated code is still compiled at run time.

After you add or change a consumer, update the files and commit them. `GeneratedHandlerCodeTests` fails in CI when they
are not current:

```bash
cd tests/Hestia.Api.Tests
HESTIA_UPDATE_HANDLER_CODE=1 dotnet run -- -class "*GeneratedHandlerCodeTests*"
git add ../../src/Hestia.Api/Internal/Generated
```

Test hosts add a recording consumer to every event (`HestiaApiFactory.Events`), so they compile their handlers at run
time (`TypeLoadMode.Dynamic`). `new HestiaApiFactory(recordEvents: false)` is a host with the real consumers only.

## Event health (T37)

**Readiness check.** It is **Degraded**, never Unhealthy, so `/health/ready` stays 200 and the apps still work:

| Check | Degraded when |
| --- | --- |
| `events-outbox` | A durable module outbox has a row that failed `Outbox:MaxAttempts` times, or a row older than `Outbox:WarnAfter`. The log line of the check names each schema and its counts. |

**Stuck outbox rows: `retry-outbox`.** The command gives the rows that failed `Outbox:MaxAttempts` times a new start
(`Attempts` 0, the next try now). The last error stays in `LastError`. The running host sends them at its next poll.
Fix the cause first (the error is in the log of the host, and in `LastError`).

```bash
docker compose run --rm -T hestia-api retry-outbox documents   # one module (its schema)
docker compose run --rm -T hestia-api retry-outbox all         # every module with durable events
```

It prints the count for each schema, for example `documents: 2 row(s) reset`. The exit code is 1 for an unknown schema.

## System alerts (T80)

The host also shows these problems on Today, in "Needs attention", so you do not have to read the log. They are the
alerts of the module `System` (alert source `System.Health`, place 900: after the modules of the user):

| Alert key | Severity | When | It goes when |
| --- | --- | --- | --- |
| `system.outbox-stuck.<schema>` | Bad | The outbox of a module has rows that failed `Outbox:MaxAttempts` times. The text has the count and the `retry-outbox <schema>` command. | No row of that outbox is at `Outbox:MaxAttempts` (for example after `retry-outbox`). |

- An outbox row that is only old (`Outbox:WarnAfter`) gives no alert: the readiness check `events-outbox` reports it.
- The alerts have no link. The clients show them with a generic icon.
