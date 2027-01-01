# Documents

The Documents module (T11, schema `documents`) keeps receipts, warranties, leases, tax slips, insurance policies, and
manuals. A document has details (title, kind, tags, issue and expiry dates, notes), one or more files, and links to
things outside the module (finance transactions and home items).

```
upload ──> files to the volume (by SHA-256) + rows and DocumentAdded (one save) ──> 201, ocrStatus Pending
                                                          OCR worker (background) ──> OcrText, Done or Failed, DocumentChanged
```

**Receipt suggestions (T100).** `GET /api/documents/{id}/suggestions` reads the OCR text with rules (no AI, no network;
`ReceiptReader`): the store (the first lines), the day of the purchase (the first date that is not in the future; for
`03/04/2026` the month comes first), and the total (the largest "total" that is not a subtotal, a tax, a saving, or the
change). It also asks the Finance module (`IFinanceQueries`) for the transactions of the same amount up to 3 days from that
day (closest first, at most 5), and finds a warranty ("2 year warranty", "warranty until …"). The clients offer one tap:
link the transaction, add a transaction with these values, set the expiry, or add a home item. Before the OCR is `Done`,
every value is null; when the finance query fails, `transactionsComplete` is false.

**Endpoints** (prefix `/api/documents`; a read-only user can call the GET endpoints only):

| Endpoint | Description |
| --- | --- |
| `POST /` | Upload, as `multipart/form-data`: `files` (one or more), `title` (default: the first file name), `kind` (`Receipt`, `Warranty`, `Lease`, `Tax`, `Insurance`, `Manual`, `Other`; default `Other`), `tags` (repeat the field, or use commas), `issuedOn` and `expiresOn` (`yyyy-MM-dd`), `notes`. Answers 201 at once, with `ocrStatus` `Pending`. |
| `GET /?kind=&tag=&q=&expiresFrom=&expiresTo=&expiring=&page=1&pageSize=20` | A page of documents, newest first. `q` is a full-text search (best match first). `expiring=soon`: from today (the host's time zone) to `Expiry:SoonDays` ahead (T86). |
| `GET /{id}` | One document, with its OCR text. |
| `PUT /{id}` | New details (all of them, JSON). The files stay. `basedOn` (optional): the `updatedAt` of the version that was edited; 409 when it changed since then, and nothing is saved. |
| `DELETE /{id}` | Deletes the document, its links, and its files. |
| `GET /{id}/files/{fileId}` | The file, as a download. `?inline=true` shows it in the browser. Files and thumbnails come with `X-Content-Type-Options: nosniff`, `X-Frame-Options: SAMEORIGIN`, and a `Content-Security-Policy` with `frame-ancestors 'self'` (an image also gets `sandbox` and no scripts; a PDF does not, because the browsers' PDF viewers do not open a sandboxed PDF). |
| `GET /{id}/files/{fileId}/thumbnail` | A JPEG preview, at most 480 pixels on its longest side (T61): the first page of a PDF (`pdftoppm`), or the photo the right way up (SkiaSharp; HEIC through `heif-convert`). Made at the first request and kept in `thumbs/` on the documents volume; `documents-clean-files` removes the thumbnails of unused files. 404 when no preview can be made. |
| `POST /{id}/ocr` | Runs the OCR again (202, `ocrStatus` `Pending`). |
| `POST /{id}/links`, `DELETE /{id}/links/{linkId}` | A link, `{ "kind": "Money.Transaction", "targetId": "<transaction id>" }`, `Home.Item` (T22), `People.Person` (T93), or `Money.Gic`. |
| `POST /by-link/counts` | `{ kind, targetIds }` (at most 200): how many documents link to each (0 included), for an icon on transaction rows (T72). A read-only query: the read-only user can call it. |
| `GET /by-link?kind=Money.Transaction&id=<transaction id>` | The documents of one thing (for T14). |

```bash
curl -b cookies -F title="Kettle receipt" -F kind=Receipt -F tags=kitchen -F expiresOn=2028-10-13 \
  -F "files=@receipt.pdf" http://localhost:5097/api/documents
curl -b cookies 'http://localhost:5097/api/documents?q=kettle'
```

**Files (D9).** The files are on a volume (`Documents:StoragePath`; in Docker the volume `hestia_documents` at
`/data/documents`). Each file is at `<first two characters of its SHA-256>/<SHA-256>`, so the same content is stored
once, also for two documents. A delete removes a file only when no other document has the same content. An upload
writes to `tmp/` first. The host finds the type in the first bytes of each file (PDF, JPEG, PNG, HEIC, WebP) and never
trusts the type or the name that the client sends. Downloads send `X-Content-Type-Options: nosniff`.

**OCR (D3, D9).** A worker in the host (`OcrWorker`) reads the `Pending` documents, oldest first, one at a time. An
upload wakes it at once. The status is in the database, so a restart loses no work.

- PDF: `ocrmypdf --skip-text` adds a text layer to the pages without text (Tesseract), then `pdftotext` reads all
  the text. A PDF with its own text keeps it.
- JPEG, PNG, WebP: `tesseract`. HEIC: `heif-convert` (or `heif-dec`) makes a PNG first.
- The text of all files goes to `ocrText` (at most 200,000 characters). A failure sets `Failed` with the error of each
  file in `ocrError`, keeps the document, and keeps the text that was found (for example the text layer of an
  encrypted PDF). `POST /{id}/ocr` runs it again. The command `documents-retry-ocr` puts all `Failed` and `NotNeeded`
  documents back to `Pending`: `docker compose run --rm -T hestia-api documents-retry-ocr`, then restart the host.
- The image has the programs and English (`tesseract-ocr-eng`). Another language needs its package in the
  `Dockerfile`, and `DOCUMENTS_OCR_LANGUAGE` (for example `eng+fra`).

**Search.** A PostgreSQL full-text index (a generated `tsvector` column with a GIN index) has the title and the tags
(weight A), the notes (B), and the OCR text (C), each in the `english` configuration (stems: "warranties" finds
"warranty") and the `simple` configuration (names, numbers, other languages). `q` uses the web search syntax
(`"exact phrase"`, `-word`). Without these operators, `q` also finds the start of each word ("toast" finds "Toaster").
The index and `q` have no accents ("quebec" finds "Québec"): `FullText` in Hestia.Platform, for Home and Journal too. The in-memory test database searches the plain text instead.

**Links.** A link has a kind and an id, both text, so later modules (Home inventory, People) can use the same table.
The first kind is `Money.Transaction`: the host asks the Finance module whether the transaction exists
(`IFinanceQueries.TransactionExistsAsync`). It never reads the finance schema. The second kind is `Home.Item` (T22): the host checks the item with the Home module
(`IHomeQueries`). When an item is deleted, `DocumentItemLinksConsumer` removes its links (with the inbox), and sends
`DocumentUnlinked` for each one; the documents stay. The third kind is `People.Person` (T93), checked with the People
module (`IPeopleQueries`); `DocumentPersonLinksConsumer` removes the links when the person is deleted. The fourth kind
is `Money.Gic`: a GIC of the Finance module, for example its certificate (`IFinanceQueries.GicExistsAsync`). Like a
transaction, a deleted GIC leaves its links; the documents stay.

**Events (durable, T38).** `DocumentAdded`, `DocumentChanged` (`Change`: `Details` or `OcrText`), `DocumentDeleted`,
`DocumentLinked`, and `DocumentUnlinked`, in `Hestia.Modules.Documents.Contracts`. A delete sends `DocumentUnlinked`
for each link first. Other modules read more with `IDocumentQueries` (`FindAsync`, `ListByLinkAsync`).

**Alerts (T15).** An alert for each document that expires in the next 30 days, or expired in the last 7 days
(`documents.expiring.<id>`, `documents.expired.<id>`, link `/documents/<id>`). Today shows them as "Needs attention"
items. The rules are an alert source in this module (`DocumentExpiryAlerts`). After `DocumentAdded`, `DocumentChanged`
(details), and `DocumentDeleted`, the consumer `DocumentAlertsConsumer` checks that one document. The timer of the
Alerts module checks all documents (a document starts to expire because time passes).
A second source (`DocumentFileAlerts`, T80) gives `documents.files-missing` from the weekly file check (see below).

| Setting (`Documents` section) | Default | Description |
| --- | --- | --- |
| `StoragePath` | (none) | The folder of the files. Required. Docker: `/data/documents` (the volume). A relative path is below the content root. |
| `MaxFileSizeMb` | `25` | The largest file. |
| `MaxUploadSizeMb` | `100` | The largest upload (all files). |
| `MaxFilesPerDocument` | `10` | The most files in one upload. |
| `MaxImageMegapixels` | `100` | The largest image (width × height). A small file can hold a huge image that takes gigabytes of memory to decode, so a larger one is refused at upload, and the thumbnails and the OCR do not decode it. The size comes from the file header (for HEIC, its `ispe` boxes). |
| `AllowedContentTypes` | all five | A subset of `application/pdf`, `image/jpeg`, `image/png`, `image/heic`, `image/webp`. |
| `Ocr:Enabled` | `true` | `false`: new documents get `NotNeeded`, and the worker does not run. |
| `Ocr:Language` | `eng` | The Tesseract language(s). Docker: `DOCUMENTS_OCR_LANGUAGE`. |
| `Ocr:Timeout` | `00:10:00` | The longest OCR of one file. |
| `Ocr:PollInterval` | `00:01:00` | How often the worker looks for `Pending` documents without an upload signal. |
| `Expiry:SoonDays`, `Expiry:ExpiredDays` | `30`, `7` | The windows of the expiry alerts. `SoonDays` is also the window of `expiring=soon`. |
| `TimeZone` | `Hestia:TimeZone` | The IANA time zone of "today" for `expiring=soon` (T86). |
| `FileCheck:Enabled` | `true` | `false`: no weekly file check (the command still works). |
| `FileCheck:Interval` | `7.00:00:00` | The time between two file checks (at most 49 days). |
| `FileCheck:FirstDelay` | `00:10:00` | The time from the start of the host to the first file check. |

The frontend's nginx must let large uploads through: its `client_max_body_size` must be at least `MaxUploadSizeMb`.

**Readiness check `documents-storage` (T59).** `/health/ready` answers 503 when the folder in `Documents:StoragePath`
does not exist, or when the host cannot write and delete a small file in its `tmp/` folder. In Docker, the cause is a
missing volume, or a volume that belongs to another user (it must belong to uid 1654). `/health/live` does not run
this check, so a volume problem does not restart the container. The answer of `/health/ready` names the check that
failed; the log of the host has the reason (see [Health checks](../README.md#health-checks)).

**Unused files: `documents-clean-files` (T59).** A stop between a document delete and its file delete can leave a file
that no document uses. A stopped upload can leave a file in `tmp/`. The command finds these files:

- a document file (`ab/abcdef…`) that no `DocumentFiles` row uses;
- a file in `tmp/`;
- only when the file is older than one hour, so an upload in progress is safe. An upload of content that is stored
  already gives the file a new time.

Without `--delete`, it only prints the files. With `--delete`, it looks at each file again, then deletes it. It never
touches other files on the volume (it prints them as `skipped`). The exit code is 1 when a delete failed.

**Missing files: `--check-missing` (T64).** A `DocumentFiles` row whose file is not on the volume cannot download, and
its OCR fails. With `--check-missing`, the command does only this check: it prints each such row
(`missing   <key> (document <id>, file <id>)`), and deletes nothing. The exit code is 2 when it finds a missing file,
0 when it finds none. To fix it, restore the file from a backup (the `hestia-<time>.documents` folder next to a dump),
or delete the document. You cannot use `--check-missing` and `--delete` together.

```bash
docker compose run --rm -T hestia-api documents-clean-files                  # list the unused files
docker compose run --rm -T hestia-api documents-clean-files --delete         # delete them
docker compose run --rm -T hestia-api documents-clean-files --check-missing  # list the rows without a file
```

**The weekly file check (T64).** A background job in the host (`FileCheckWorker`) does both checks some minutes after
the start, and then every 7 days. It deletes nothing. It logs a warning:

- with the count and the bytes of the unused files: `Documents: 2 unused file(s) on the documents volume, 8423 bytes`;
- for each row whose file is missing, with the document id and the file id.

A clean volume gives one information line. To see the results: `docker compose logs hestia-api | grep "Documents:"`.

**Alert: missing files (T80).** When the last weekly check found rows whose file is missing, Today shows the alert
`documents.files-missing` (severity Bad) in "Needs attention", with the count, the day of the check, and the command
that lists the rows (`--check-missing`). The alert uses the stored result of the check: it does not read the volume
again. At each alert check (every 15 minutes), it looks again at only those rows and files, so the alert goes when you
restore the files or delete the documents. A new missing file shows after the next weekly check. The result is in
memory: after a restart, the open alert stays as it is until the first check (`FileCheck:FirstDelay`). The command
`documents-clean-files` runs in its own process, so its result does not change the alert.

The host can run at the same time. Make a backup first if you are not sure (`docker compose exec backup backup.sh once`).

**Errors.** A request body that cannot be read (for example `"kind": "Spaceship"`, or JSON that is not complete) gets
400 with problem details, in Development and in Production. A body over the size limit of Kestrel gets 413, and a body
with the wrong content type gets 415 (T59).
