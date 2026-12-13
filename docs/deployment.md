# Docker

`docker-compose.yml` starts the host (`hestia-api`), its PostgreSQL (`hestia-db`, database `Hestia`), and the `backup` service ([Backups](#backups)).
The document files are in the volume `hestia_documents` (T11). The image has the OCR programs (ocrmypdf, Tesseract with
English, pdftotext, and the HEIF tools).
The project makes the network `hestia`. The frontend's compose project joins it, so start this project first.

```bash
cp .env.example .env          # set POSTGRES_PASSWORD
docker compose up -d --build
curl http://localhost:5097/health/ready
HESTIA_USERNAME=... HESTIA_PASSWORD=... docker/smoke-test.sh http://localhost:5097
```

The clients reach the host through the frontend's nginx: `API_UPSTREAM=http://hestia-api:8080` in the frontend's
`.env` (the default).

`docker/smoke-test.sh` checks a running host end to end: the health checks, sign-in, the session cookie, a module call,
a finance call, sign-out, and 401 without a session. The account comes from `HESTIA_USERNAME` and `HESTIA_PASSWORD`.

CI does the same. It runs the smoke test, checks that the Finance module answers, and checks that a module event
reaches its consumer.

## Backups

The `backup` service (container `hestia-backup`) dumps the `Hestia` database when the stack starts, and then every
night at `BACKUP_AT` (03:00, Toronto time, `TZ`). The dumps contain all module schemas. They use `pg_dump` 17, from the
same image as the database, in the custom format of `pg_restore`.

**Where the backup files are:** in the Docker volume `hestia_backups`, as `hestia-<date>_<time>.dump`.

**Document files (T11).** After each dump, the service copies the document files (the volume `hestia_documents`) into a
folder next to the dump, with the same name: `hestia-<date>_<time>.documents/`. A file that the previous copy has
already becomes a hard link to it (a file never changes: its name is its SHA-256), so each copy takes space only for
the new files. The copy comes after the dump: an upload stores its file before its row, and a delete removes the file
after its row, so the files of all rows in the dump are in the copy. The folders go away with their dumps after
`BACKUP_KEEP_DAYS`. One backup job for both keeps the rows and the files together: a separate file backup could
restore files from another day than the rows.

- `docker compose exec backup ls -l /backups` lists them.
- `docker volume inspect hestia_backups` shows the folder on this machine (usually `/var/lib/docker/volumes/hestia_backups/_data`, readable by root only).
- `docker compose cp backup:/backups/hestia-2026-10-11_030000.dump .` copies one dump out of the volume.

Dumps older than `BACKUP_KEEP_DAYS` (14) are deleted after each successful dump. The files have mode 600 and belong to
the image's `postgres` user (uid 999). When the newest dump is older than 26 hours, `docker compose ps` shows the
container as unhealthy. `docker compose logs backup` tells you why.

To keep the dumps in a folder on this machine, not in the volume, set `BACKUP_DIR=./backups` in `.env`. Also set
`BACKUP_UID` and `BACKUP_GID` to your user (`id -u` and `id -g`), so the dumps belong to you.

**The dumps are sensitive.** Each dump is the whole database: the financial history, the password hash, and the
session data. A backup on the same disk does not survive a disk failure. Copy the dumps to a different place, and
encrypt the copy, for example with [age](https://age-encryption.org) (`age -r <public key> -o <file>.age <file>`).

```bash
docker compose exec backup backup.sh once      # make an extra dump now
docker compose exec backup backup.sh verify    # restore the newest dump into a scratch database and check it (T99)
```

### The restore check and the backup status (T99)

A backup that nobody restored is only a hope. After each nightly dump, the backup service restores it into a scratch
database (`Hestia_restore_check`, never the real one). It checks that the dump has the module schemas with their
tables, and that every document file of the dump is in its `.documents` folder. Then it drops the scratch database.
`BACKUP_VERIFY=false` turns the check off.

The service writes the result of the dump and of the check into `hestia.json` in the volume `hestia_backup_status`.
The file has no secrets. Hestia.Api reads it (`Backups:StatusPath`, `/status` in Docker):

- the readiness check `backups` is `Degraded` (still 200) when a dump failed, the newest dump is older than 26 hours
  (`Backups:MaxAge`), the newest restore check failed, or it is older than 3 days (`Backups:VerifyMaxAge`);
- the same problems are System alerts on Today and in `GET /api/alerts`: `system.backup.<name>` and
  `system.restore-check.<name>` (Bad). The phone notifies them like the other alerts.

### Restore a backup

`docker/restore.sh` replaces the current database with a dump. All data since that dump is lost.

1. Go to the directory with `docker-compose.yml`. The stack must run (`docker compose up -d`).
2. Find the dump: `docker compose exec backup ls -l /backups`.
3. Run `docker/restore.sh hestia-2026-10-11_030000.dump` (a file name in the volume).
   For a dump on this machine (for example a decrypted copy), give its path: `docker/restore.sh ~/hestia.dump`.
4. Wait for `Restored ...`. Then check the host: `curl http://localhost:5097/health/ready`.

The script does these steps:

1. It saves the current database as `before-restore-<time>.dump` in the volume, with its document files
   (`before-restore-<time>.documents/`). The nightly clean-up does not delete these. Delete them yourself when you do
   not need them.
2. It stops `hestia-api`.
3. It drops all schemas of the database, and restores the dump, in one transaction. If a step fails, the database
   stays as it was.
4. T11: it puts back the document files from the `.documents` folder next to the dump (in the volume, or next to the
   file on this machine), removes the files that came after the dump, and gives the files back to the host's user
   (1654). Without that folder, it says so and does not touch the files.
5. It starts `hestia-api` again. The host applies the migrations that are newer than the dump.

To restore a copy from another place, copy both the `.dump` file and its `.documents` folder.

To undo a restore, restore the `before-restore-<time>.dump` file in the same way.

CI checks the backups in the Docker job (`docker/ci/backup-restore-check.sh`). It adds a Sample item and a document
with a file, makes a dump, restores the dump into an empty database, and checks the `sample` schema, the item, the
document, and the copy of its file. Then it runs `docker/restore.sh` with a dump from the volume and with a file (and
its `.documents` folder) on the runner, and checks that the document downloads its file and that the later document
and its file are gone.
