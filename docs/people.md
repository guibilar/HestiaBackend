# People

The People module (T20, schema `people`) is a small personal CRM: the people the user cares about, the contacts with
them, a reach-out reminder, birthdays, gift ideas, and things lent or borrowed. A person links to documents, tasks, home
items, and transactions.

**Data.** A person has a name (required, at most 200 characters), a nickname, a relationship (free text, for example
`Friend`), groups (as tags: lower case, `|a|b|`), a birthday (month and day, and the year when known), an email, a phone,
notes, and a reach-out reminder in days (`contactEveryDays`, 1 to 3650). A contact (`interaction`) has a day, a kind
(free text, for example `Call`), and a note; the latest contact is the person's `lastContactOn`. A gift idea has a title,
notes, a price, an occasion, and `givenOn` (empty: still an idea). A loan has a thing, a direction (`Lent` or
`Borrowed`), the day of the loan, a due day, and `returnedOn` (empty: open).

**Import (T105).** `POST /api/people/import` takes the text of a vCard file (`vCard`: vCard 2.1 from Android with
QUOTED-PRINTABLE, 3.0 from iPhone or Google Contacts, or 4.0) or a list of people (`people`, as for `POST /api/people`;
the Android app reads the phone contacts). It reads the name, the nickname, the first email and phone (the preferred or
mobile one first), the birthday, the note, and the categories as groups; the other emails and phones, and the company,
go into the notes. A contact that matches a person (the same email, then the same phone by its last 10 digits, then the
same name) only fills the empty details of that person and adds its groups: the import never overwrites. `dryRun`
(default `true`) gives the preview; `only` imports the chosen indexes. Each contact has an action: `Add`, `Merge` (with
`newFields`), `Same`, or `Skip` (with the reason). At most 2000 contacts.

**Reminder.** With `contactEveryDays`, `contactDueOn` is the last contact (or, without one, the day the person was added)
plus the reminder; the person is `contactOverdue` after that day. **Birthdays:** February 29 is February 28 in other
years; `nextBirthday` is today or later.

**Endpoints** (prefix `/api/people`; a read-only user can call the GET endpoints only):

| Endpoint | Description |
| --- | --- |
| `GET /summary` | `date`, `peopleCount`, `reachOut` (overdue reminders, most overdue first), `upcoming` (birthdays in the next 30 days: `date`, `days`, `age`, `giftIdeas`), `openLoans`, `overdueLoans`. |
| `GET /groups` | The groups in use with `count`. |
| `GET /?group=&q=&sort=name\|contact&page=1&pageSize=20` | A page of people. `q`: words in the name, nickname, relationship, groups, email, phone, notes. `sort=contact`: reach-out day first. |
| `POST /`, `GET /{id}`, `PUT /{id}`, `DELETE /{id}` | A person (`PUT` replaces all details; with `basedOn`, the `updatedAt` of the version that was edited, it is 409 when the person changed since then). `GET` has the latest 20 contacts, the gift ideas, the loans, the links, and `linkedFrom` (documents and tasks that link to the person, T93). |
| `GET /{id}/interactions`, `POST /{id}/interactions`, `PUT /interactions/{id}`, `DELETE /interactions/{id}` | Contacts (`occurredOn`, default today; not in the future). |
| `POST /{id}/gifts`, `PUT /gifts/{id}`, `DELETE /gifts/{id}` | Gift ideas. |
| `GET /loans?status=open\|returned\|all`, `POST /{id}/loans`, `PUT /loans/{id}`, `DELETE /loans/{id}` | Loans of all people. |
| `POST /{id}/links`, `DELETE /{id}/links/{linkId}`, `GET /by-link?kind=&id=` | Links: `Documents.Document`, `Money.Transaction`, `Tasks.Task`, `Home.Item`. |

```bash
curl -b cookies -H 'Content-Type: application/json' \
  -d '{"name":"Marco Silva","groups":["Friends"],"birthday":{"month":11,"day":2},"contactEveryDays":42}' \
  http://localhost:5097/api/people
curl -b cookies -H 'Content-Type: application/json' -d '{"kind":"Coffee"}' http://localhost:5097/api/people/<id>/interactions
```

**Links.** The host checks the target with `IDocumentQueries`, `ITaskQueries`, `IHomeQueries`, or `IFinanceQueries`. `PersonLinkCleanupConsumer` removes the links on `DocumentDeleted`, `TaskDeleted`,
and `ItemDeleted`, with the inbox. Documents and tasks can also link to a person (kind `People.Person`, T93): the person
page lists them in `linkedFrom`, and `GET /by-link` gives the people of a document or a task from both sides of the link.

**Events (durable, T38).** `PersonAdded`, `PersonChanged` (`Details` or `Links`), `PersonDeleted`, `InteractionChanged`,
`GiftChanged`, `LoanChanged` (`Change`: `Added`, `Changed`, `Deleted`), in `Hestia.Modules.People.Contracts`. Other
modules read people with `IPeopleQueries`.

**Alerts.** Source `People.Reminders`, all Neutral, link `/people/<id>`: `people.reach-out.<id>` (an overdue reminder),
`people.birthday.<id>` (today or in the next 7 days; values `person`, `date`, `days`, and `age` when the year is known),
and `people.loan-overdue.<loan id>` (an open loan after its due day). Each check looks at all people (a short list).
`PeopleAlertsConsumer` asks for a check after the person, contact, and loan events. No Today tile in v1.

| Setting (`People` section) | Default | Description |
| --- | --- | --- |
| `TimeZone` | (shared) | An override of `Hestia:TimeZone`. Leave it empty. |
| `BirthdayAlertDays` | `7` | A birthday in these days is an alert. |
| `UpcomingDays` | `30` | The birthdays in the summary. |

**Backups.** The `people` schema is in the Hestia database. The CI backup check restores a person with a contact.
