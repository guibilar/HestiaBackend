# Test

```bash
dotnet test                                     # in-memory database (fast)
HESTIA_TEST_POSTGRES=container dotnet test      # PostgreSQL in Docker (Testcontainers)
```

`HESTIA_TEST_POSTGRES` can also be the connection string of a PostgreSQL server that you run yourself.
The OCR tests of the Documents module run the real programs when `ocrmypdf`, `pdftotext`, and `tesseract` are on the
`PATH` (CI installs them); else they are skipped. The other Documents tests use a fake OCR.
Each test host gets its own database, and the tests delete it at the end.
Each `HestiaApiFactory` records the events that reach its consumers, for every event type (`factory.Events`).
`factory.Restarted(settings)` makes a new host on the same database, to test a restart (T38).
Each `HestiaApiFactory` signs every request in as a test user with full access (`TestSignIn`), so module tests do not
sign in. The header `X-Test-Read-Only` makes a request read-only. `new HestiaApiFactory(signedIn: false)` uses the real
sign-in (see `tests/Hestia.Modules.Identity.Tests`). `FakeFinance` stands in for `IFinanceQueries` in the tests of
the other modules: an in-memory fake. A test gives it typed data (`Transactions`, `Budgets`, `Accounts`, the reports),
makes queries fail (`Failing`, `FailAll`), and reads the calls (`Calls`, `Arguments<T>`). `FinanceData.Fake()` has sample data.

CI also runs these checks:

```bash
sh scripts/check-vulnerable-packages.sh                     # after dotnet restore
dotnet format style --verify-no-changes --severity warn
dotnet tool restore && sh scripts/check-migrations.sh       # after dotnet build
```

The vulnerability check fails when a shipped package (direct or transitive) has an advisory of moderate severity
or worse. Test-only packages do not block. In CI, the check writes its findings as annotations on the run (T55):

- one error per vulnerable shipped package, with the name, the version, the severity, and the advisory link;
- one notice per vulnerable test-only package.

## Test results as annotations

The two CI test steps write TRX files (`--report-xunit-trx`, from xUnit v3, with no extra package).
After each test step, `scripts/test-annotations.py` reads them and writes annotations on the run:

- one notice per test project, with the totals, for example
  `Tests (in-memory): Hestia.Api.Tests — 120 passed, 0 failed, 2 skipped`;
- one error per failed test, with the test name, the test project, and the first six lines of the message;
- a warning if a test step wrote no TRX file (for example, a crash before the results).

The labels are `in-memory` and `postgres`. The step also runs when the tests fail.
GitHub shows at most 10 errors per step. After 9 failed tests, one more error gives the count of the others.
Task sessions cannot read the CI logs, but they can read these annotations (for example with
`gh api repos/guibilar/HestiaBackend/check-runs/<id>/annotations`).

To see the same output locally:

```bash
dotnet test --results-directory TestResults/local --report-xunit-trx
python3 scripts/test-annotations.py local TestResults/local
```

## CI artifacts

CI uploads no artifacts. Artifacts count against the storage quota of the GitHub account, and when the quota is
full, every upload fails. If a new step must upload one, set a short `retention-days` (7 for pull requests,
30 for `main`) and `continue-on-error: true`. Then add a step that writes a `::warning::` annotation when the
upload fails, so that a full quota does not hide the real result.
