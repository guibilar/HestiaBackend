# Home

The Home module (T22, schema `home`) keeps the rooms of the home and the things in them: where each thing is, what it
cost, its serial number, and its warranty. An item links to its documents (receipt, manual, warranty), its purchase
(a finance transaction), and its maintenance (tasks). The list can go out as a CSV file for an insurance claim.

**Data.** A room has a name (unique in any letter case, at most 100 characters) and a sort order. The module starts with
no rooms. An item has a name (required, at most 200 characters), a room (optional), a category (free text, for example
`Appliance`), a brand, a model, a serial number, a quantity (default 1), a purchase date, a purchase price, a current
value, the last day of its warranty, notes, and tags. Amounts are plain decimals in the one app currency (the clients
show CAD), rounded to cents. **The prices are for one item.** The value of an item (`value`) is the current value, else
the purchase price, else 0, multiplied by the quantity. The totals and the export use it.

**Endpoints** (prefix `/api/home`; a read-only user can call the GET endpoints only, also the export):

| Endpoint | Description |
| --- | --- |
| `GET /rooms` | All rooms in list order, with `itemCount` and `totalValue`. |
| `POST /rooms` | A new room, JSON: `name`, `sortOrder` (optional; default: after the last room). 409 for a name that exists. |
| `PUT /rooms/{id}` | A new `name`, and `sortOrder` (optional; without it, the place stays). |
| `DELETE /rooms/{id}` | Deletes a room without items. A room with items gets 409. |
| `PUT /rooms/order` | `{ "roomIds": [ ... ] }`: all room ids, each one time, in the new order. |
| `POST /items` | A new item, JSON: `name` (required), `roomId`, `category`, `brand`, `model`, `serialNumber`, `quantity`, `purchasedOn`, `purchasePrice`, `currentValue`, `warrantyUntil`, `notes`, `tags`, `links` (`[{ "kind": "Documents.Document", "targetId": "<id>" }]`). Answers 201. |
| `GET /items?room=&category=&tag=&q=&warranty=&page=1&pageSize=20` | A page of items, by name (with `q`: best match first). `room`: a room id, or `none`. `category`: any letter case. `q`: full-text search. `warranty`: `active` (ends today or later), `expiring` (ends in the next 30 days), `expired` (ended before today). |
| `GET /items/{id}` | One item, with `links`, `documents` (from both sides of the link), and `maintenance` (the tasks, from both sides, by due date). |
| `PUT /items/{id}` | New details (all of them, as for `POST /items` without `links`). The links stay. `basedOn` (optional): the `updatedAt` of the version that was edited; 409 when it changed since then, and nothing is saved. |
| `DELETE /items/{id}` | Deletes the item and its links. Documents and tasks lose their links to it. |
| `POST /items/{id}/links`, `DELETE /items/{id}/links/{linkId}` | A link: `Documents.Document`, `Money.Transaction`, or `Tasks.Task`. |
| `GET /items/by-link?kind=Documents.Document&id=<document id>` | The items of one thing: the items that link to it, and the items that the document or the task links to. |
| `GET /items/export.csv?room=&category=&tag=&q=&warranty=` | The items (all, or the list filters) as CSV. |
| `GET /summary` | `date`, `itemCount`, `totalValue`, `rooms` (each room, then one entry with `roomId` null for the items without a room), `warrantiesEnding` (30 days). |
| `GET /maintenance` | All maintenance (T89): the open tasks linked to an item from either side (`taskId`, `title`, `dueOn`, the repeat, `lastDoneAt`, `itemId`, `itemName`, `roomName`), by due date. |
| `GET /categories` | The categories in use, by name, with `count` (T89). For a category picker. |

```bash
curl -b cookies -H 'Content-Type: application/json' -d '{"name":"Kitchen"}' http://localhost:5097/api/home/rooms
curl -b cookies -H 'Content-Type: application/json' \
  -d '{"name":"Dishwasher","roomId":"<room id>","brand":"Bosch","purchasePrice":899.99,"warrantyUntil":"2027-03-01"}' \
  http://localhost:5097/api/home/items
curl -b cookies -o inventory.csv http://localhost:5097/api/home/items/export.csv
```

**Search.** `q` is a full-text search (a generated `tsvector` column with a GIN index, as Documents) in the name, the
brand, the model, the serial number, the category, the notes, and the tags, with the web search syntax, the start of each word, and no accents, as Documents.

**Links.** As in Documents and Tasks: a kind and an id, both text. The host checks that the thing exists: a document
with `IDocumentQueries`, a task with `ITaskQueries`, a transaction with `IFinanceQueries` (a failed query:
500). Documents and Tasks have the new link kind `Home.Item`, checked with `IHomeQueries`. Each module removes its links
when the target is deleted, with the inbox:

- Home (`ItemLinkCleanupConsumer`): `DocumentDeleted` and `TaskDeleted`;
- Documents (`DocumentItemLinksConsumer`) and Tasks (`TaskItemLinksConsumer`): `ItemDeleted`.

**Maintenance** has no data of its own: a maintenance job is a (repeated) task with a `Home.Item` link, or a task that
the item links to. `GET /items/{id}` lists them in `maintenance`, with the next due date.

**CSV export.** One row per item: Room, Name, Category, Brand, Model, Serial number, Quantity, Purchase date, Purchase
price, Current value, Warranty until, Documents (the titles, with `; `). Rows by room (room order, items without a room
last), then by name. UTF-8 with a byte order mark, CRLF line ends, RFC 4180 quotes. Dates are `yyyy-MM-dd`, amounts
`0.00` with a point. A text that starts with `=`, `+`, `-`, or `@` gets an apostrophe first, so a spreadsheet does not run
it as a formula.

**Events (durable, T38).** `ItemAdded`, `ItemChanged` (`Change`: `Details` or `Links`), `ItemDeleted`, and `RoomChanged`
(`Change`: `Added`, `Renamed`, `Deleted`; a new order raises no event), in `Hestia.Modules.Home.Contracts`. Other modules
read items with `IHomeQueries` (`FindItemAsync`, `ListByLinkAsync`).

**Alerts.** Source `Home.Warranty`: `home.warranty-ending.<id>` (Neutral, link `/home/items/<id>`) for each item whose
warranty ends today or in the next 30 days, with the name, the day, and the days left. **No double alert:** an item has
no alert when one of its documents expires on the same day (the Documents alert covers it). `HomeAlertsConsumer` asks
for a check after each item event, after a document link to or from an item, and after new document details. Home has no
Today tile in v1.

| Setting (`Home` section) | Default | Description |
| --- | --- | --- |
| `TimeZone` | (shared) | An override of `Hestia:TimeZone`. Leave it empty. |
| `WarrantySoonDays` | `30` | The days of "ends soon": the alerts, `warranty=expiring`, and the summary. |

**Backups.** The `home` schema is in the Hestia database, so the backup job (T24) dumps it. The CI backup check restores
a home item with its room (`docker/ci/backup-restore-check.sh`).
