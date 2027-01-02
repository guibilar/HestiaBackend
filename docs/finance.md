# The Finance module

The Finance module (`src/Modules/Finance/`, schema `finance`) was the service PersonalFinanceInsightsBackend. It moved
into the host as one module, with its services and repositories unchanged. Its endpoints are minimal APIs now. This document describes its
API. The endpoints keep their paths (`/api/Accounts`, `/api/Transaction`, and the others), so the clients did not change.

- Sign-in: the Identity module of the host. Each example below needs the session cookie or the read-only token
  (see [Sign-in](sign-in.md)).
- The day of the reports follows `Hestia:TimeZone`.
- Other modules read finance data through `IFinanceQueries` (`Hestia.Modules.Finance.Contracts`).
- The events are in `Hestia.Modules.Finance.Contracts` (`Events/FinanceEvents.cs`). The module writes them to its
  outbox (`finance.EventOutbox`) in the same transaction as the change.

## Accounts

Statements are imported into accounts. Every database starts with three, one per kind: "Chequing",
"Savings" and "Credit card" (transactions stored before accounts existed are on them). Add more for a second
card or bank account, rename them, or delete one that has no transactions (deleted ones included: they are
what keeps a re-import from adding them back). An account's kind (`Chequing`, `Savings`, `CreditCard`,
`Investment`) never changes; it decides what its transactions mean when no flow rule says otherwise. Savings and
investment movements are transfers by default and keep their category. They
make the savings change and the invested amount of the cash-flow report.

- `GET /api/Accounts`: `{id, name, type, format, transactionCount, lastTransactionDate, plan, contributionRoom,
  contributionRoomYear, depositedThisYear, withdrawnThisYear, roomLeft, balance}`, by kind then name.
  `lastTransactionDate` (the latest row, deleted ones included) and the latest balance's date say how far the account's
  imported statements reach; `lastImportedAt` is when a statement was last imported into it (UTC, even one that added
  nothing new), for the reminders to import.
- `POST /api/Accounts` `{name, type, format?, plan?, contributionRoom?, contributionRoomYear?}`, `PUT /api/Accounts/{id}`
  (the same without `type`): names are trimmed, up to 100 characters, and unique ignoring case (409 otherwise).
  `format` is the layout of the bank's statement files, `Cibc` (the default), `Neo`, `Wealthsimple`, `EqBank` or `Manual` (no statement files:
  transactions are added by hand, and importing into it is refused); it can be corrected later, the kind can't. Fields
  left out of a `PUT` stay as they are.
- `DELETE /api/Accounts/{id}`: 409 while it has transactions; its balances go with it.

### Registered plans and contribution room

A savings or investment account can be held in a registered plan, `plan`: `Tfsa`, `Rrsp` or `Fhsa` (`None` clears it,
and its room, as another plan does unless the request gives that plan's room; other kinds are a 400). `contributionRoom` is the plan's room for `contributionRoomYear` (this year when
left out; 2009 to this year), as the CRA's My Account shows it: for a TFSA, the room on January 1. The account then
says this year's transfers in (`depositedThisYear`: the contributions) and out (`withdrawnThisYear`: for a TFSA, room
again next January), and `roomLeft`: this year's room less this year's deposits, or null until this year's room is
entered. A transfer straight from or to another plan of the same kind (Wealthsimple's `TRFINTF`, `TRFOUTTF` and
`WIREINTF` rows) is neither: it uses no room and gives none back.

### Balances and net worth

A balance is what an account holds at the end of a day, as its bank or broker shows it (for a card, what it owes):

- `GET /api/Accounts/{id}/Balances`: newest first.
- `POST /api/Accounts/{id}/Balances` `{date, amount}`: one per day, so entering another for the day replaces it; not in
  the future (400), though tomorrow is taken as today (a device east of `Hestia:TimeZone` can already be there).
- `DELETE /api/Accounts/{id}/Balances/{balanceId}`.

`GET /api/Reports/net-worth` gives each account's balance today, the assets, what the cards owe and the net worth, and
the same at the end of each of the last twelve months. After a balance, the account's transactions carry it on (not the
ignored ones); before its first one, a bank account's or card's transactions carry it back to just before the first
transaction imported. An investment's value also moves with the market, so it is known only from its first balance, and
only money in and out of it (transfers) moves it between balances: enter its balance now and then. `movedSince` says a
balance today includes transactions after the last one entered.

## Import bank statements

Upload a CIBC CSV export with the id of the account it belongs to:

```bash
curl -F file=@cibc_credit.csv -F accountId=5b0c4b8e-3f5e-4c1a-9d53-0c2f7a1e8a03 http://localhost:5097/api/Transaction/Import
# {"read":42,"added":40,"skipped":2,"gicPayments":0}
```

Re-importing a statement, or an overlapping one, only adds rows that aren't stored yet; identical
purchases on the same day are kept. Every row is imported; categories and flows come from the rules stored in
the database (see [Category rules](#category-rules) and [Flows](#flows)).

Each account's format decides how its file is read, and a file in another format is refused with 400 and a message
saying so (a CIBC file has no header line; a Neo file has one), instead of being read as nothing.

A file that doesn't look like the account's is refused with 409 and `"code": "account-mismatch"`: a credit card
export (CIBC's carry the card number) imported into a bank account, or a statement most of whose rows (at least
3) are already stored on another account. Sending `confirmed=true` imports it anyway.

Rent is imported as paid: the payment on the chequing statement (e.g. `HILLTOP PROPERTY MGMT RENTAL PAYMENT`), in the
Rent category by the category rules. It used to be generated instead (a fixed "Monthly Rent" row on the 1st
of every month a chequing statement covered, with the real payment dropped). Those rows are kept for the months
already stored, with their category locked. Importing a chequing statement that has a month's real rent payment
hides that month's "Monthly Rent" row, so rent counts once; it can be restored from the deleted transactions.

Statements are read as UTF-8, or as Windows-1252 when the file isn't valid UTF-8 (e.g. re-saved in Excel).
A date or an amount that a spreadsheet rewrote (`05/01/2026`, `(12.00)`) refuses the file with 400 rather than being
guessed or its row dropped: download the statement again and import that.
Transactions are duplicates only within the same account.

### Adding transactions by hand

`POST /api/Transaction` `{date, description, amount, transactionType, accountId, categoryId?, flow?, allowDuplicate?}`
adds one transaction, for accounts without an importer (statement format `Manual`) or a purchase that isn't on a
statement yet. The amount is positive and `transactionType` (`Debit` or `Credit`) says which way the money moved.
The date is from 2000 to a year from today; another year (a typo) is a 400. Like every date the API reads (the
filters' and a custom budget's too), it is the calendar day as written: `2026-09-01T23:30-04:00` is September 1st. Without `categoryId` and `flow` the rules decide, as for an imported row; a given one is kept when the rules are
re-applied, and a flow that doesn't fit the direction is a 400. An identical transaction (same account, day, amount
and description) is a 409 unless `allowDuplicate`, for two purchases that really were the same.

### Neo Financial

Neo exports CSV for its credit card and for Everyday and Savings accounts (from the website: Download CSV). The
export starts with a header line and has one signed amount per row, negative for
money out. Columns are found by name (`Transaction Date`, `Description`, `Amount`; `Status` and `Posted Date` are
optional), so their order doesn't matter. The date is the transaction date, not the day it posted. Only `Posted` rows
are imported: a pending row shows up again once it posts, possibly worded differently. Runs of spaces in merchant
names ("CALGARY       CAN") are collapsed to one.

Neo card payments read "Payment Received - Thank you"; a flow rule makes them transfers, so paying the card doesn't
count as a refund.

Neo's monthly **PDF statements** (Savings, Everyday, Chequing: in the app, Accounts → the account → Manage →
Statements) import into a `Neo` account too, so months the CSV doesn't reach can be filled in. The file is recognised
as a PDF by its first bytes. Rows come from the transactions table (the transaction date, with the year from the
statement's period, so a December row in a statement running into January keeps its year; the description, wrapped
lines joined; credits as money in and the negative debits as money out). Each row must take the previous balance to
its own and the last to the closing balance, starting from the summary's opening balance: when they don't, the
statement is refused (400, naming the row) and nothing is imported. As with CSV files, rows already imported are
skipped, so overlapping months add nothing twice. Paying the Neo card from Everyday ("Payment to Credit") is a
transfer.

### EQ Bank

EQ Bank exports CSV from an account's Details page (the file is named after the account number, "123456789
Details.csv"). It starts with a header line, `Transfer date,Description,Amount,Balance`, then one row per movement,
newest first, with one signed amount written with "$" ("-$400.00" is money out) and the balance after the row. Columns
are found by name. Every row is imported; transfers between EQ accounts and from linked banks follow the flow rules
(transfers, for a savings account). When every row's balance is the previous one's plus its amount, the newest row's
balance becomes the account's balance on that day, as a PDF statement's closing balance does (the import's response
says it); when they don't chain (a row missing), the rows still import, without a balance. An EQ file imported into a
`Cibc` account is refused with a message naming the format, instead of its balance being read as money in.
A row with more filled columns than the header (an amount like `$8,000.00` left out of quotes, by an edit) is refused
rather than imported as $8. EQ words a transfer between two of its accounts the same on both sides, so a sub-account
fed by the main one isn't taken for the main account's file: the check for a file picked into the wrong account matches
rows by their direction too.

### Wealthsimple

Wealthsimple has no export, but its monthly **PDF statements** (Documents → Statements: TFSA, RRSP, FHSA,
non-registered) import into a `Wealthsimple` account. Rows come from the Activity table: the date, the statement code
(`CONT`, `BUY`, `DIV`, …; the list is on the statement's last page) and the description, imported as one description
starting with the code ("CONT Contribution (executed at 2026-03-02)"), the debit as money out and the credit as money
in. Rows that move no cash (a stock dividend) are left out. Each row must take the cash balance to its own, from the
summary's last statement cash balance to its closing cash balance, or the statement is refused and nothing is
imported.

Only cash moves, so the code decides what a row means, and the rules can't change it: deposits, contributions and
withdrawals (`CONT`, `DEP`, `TRFIN`, `TRFINTF`, `WIREIN`, `WIREINTF`, `E_TRFIN` for an Interac e-Transfer in, `WD`, `WDQ`,
`TRFOUT`, `TRFOUTTF`, `E_TRFOUT`, `HBP`, `LLP`, `OBP`) follow the flow rules like any other (transfers, for an investment account); fees and taxes are spending;
bonuses and grants are income; everything else (buying and selling, dividends, interest, currency exchange) stays inside
the account and is ignored. The statement's portfolio value ("Total Portfolio", at market value) becomes the account's
balance on the period's last day, replacing one entered for that day; the import's response says it (`balance`,
`balanceDate`), so a month without activity still moves the net worth.

## Flows

Every transaction has a flow, which decides where the reports count it:

| Flow | Meaning | Allowed for |
|---|---|---|
| `Spending` | counts as spending | money out |
| `Refund` | money back, reduces spending | money in |
| `Income` | counts as income | money in |
| `Transfer` | between your own accounts (a card payment, moving money to savings) | both |
| `Ignored` | not counted anywhere (e.g. a pending hold) | both |

A flow rule is a keyword and a flow; the rule with the longest keyword the description contains (ignoring case)
wins, and income and refund rules only apply to money in. Without a matching rule, money out is spending, money in
is income on chequing and a refund on a credit card, and everything on a savings account is a transfer.

- `GET /api/FlowRules`: `{id, keyword, flow}`, by keyword.
- `POST /api/FlowRules` `{keyword, flow}`, `PUT /api/FlowRules/{id}`, `DELETE /api/FlowRules/{id}`: keywords are
  stored trimmed and upper-case, up to 100 characters, and unique (409); a `Spending` rule is refused (400).

`RulePacks` in `import-rules.json` are extra starter sets, one per bank (`Neo` for now). Each is copied into the
database once, after the rules already there and skipping keywords that already have one, so a database seeded before
the pack existed gets it too, and nothing edited in the app is overridden (a rule the pack adds can only apply where
none of yours match first).

`FlowRules` in `import-rules.json` is only the initial set (transfers, card payments, pending holds, income
sources), copied into the database once like the category rules. Before flows existed, rows matching those
keywords were dropped at import, and so was money in on chequing that wasn't a known income; the migration
gives stored rows the flow the reports gave them (purchases spending, card credits refunds, chequing credits
income, savings transfers).

## Correcting transactions

`PUT /api/Transaction/{id}` `{description, categoryId, flow?, note?, tagIds?}` changes a transaction's description,
category and flow (a flow the other way is refused with 400), its note (up to 500 characters; empty clears it, left
out keeps it) and its tags (the full set; left out keeps them, a tag that doesn't exist is a 400). A category or flow picked by hand is locked:
`POST /api/Transaction/ApplyRules` re-runs the current category and flow rules over everything else (hidden
rows are left alone, and so are the categories of savings accounts' rows). Editing never changes the duplicate
hash, so re-importing the statement still skips the row.

### Notes and tags

Tags are free labels across categories ("Vacation 2026", "Tax deductible"): `GET /api/Tags` lists them by name
with how many visible transactions carry each, `POST /api/Tags` `{name}` adds one (201; a name already used,
ignoring case, is a 409), `PUT /api/Tags/{id}` renames it and `DELETE /api/Tags/{id}` removes it from every
transaction (204). Names are trimmed, single-spaced and up to 40 characters.

Transactions carry `note` and `tags` (`{id, name}`, by name). `GET /api/Transaction?tagId=` keeps those with a tag,
and so do the breakdown and the reports' transaction criteria; the description search also looks in notes. A
`note` can be given when adding a transaction by hand.

## Categories

Categories are data, edited in the app (the frontend's Categories page). Every database starts with the eleven there
were before that (Dining, Groceries, Other, Rent...), with fixed ids and the colours the app always gave them; a
migration moved the stored transactions, rules and budgets onto them.

- `GET /api/Categories`: `{id, name, color, transactionCount, ruleCount, isFallback, builtInReason}` by name
  (`isFallback` marks Other, whatever it is called now). The counts include
  deleted transactions, which move with the category too.
- `POST /api/Categories` `{name, color}`, `PUT /api/Categories/{id}` `{name, color}`: names are trimmed, up to 50
  characters and unique ignoring case (409 otherwise); `color` is `#RRGGBB`, stored upper-case. Renaming or
  recolouring shows everywhere at once: everything refers to the category by id.
- `DELETE /api/Categories/{id}?moveTo={id}`: moves its transactions (deleted ones included) and rules to `moveTo`
  (`Other` when omitted), then deletes it; a budget that counted it stops counting it. `Other` (where transactions no
  rule matches go) and `Rent` (whose payments replace the generated monthly rent) are built in: they can be renamed
  and recoloured, but deleting them is a 409 with the reason, also given as `builtInReason`.

Transactions, rules and budgets take categories by id (`categoryId`, `categoryIds`) and return them as
`{id, name, color}`. The reports list their categories the same way and key each month's values by category name.

## Category rules

A rule is a keyword and a category: a transaction whose description contains the keyword (ignoring case)
gets the category. Rules are checked in order and the first match wins; no match means `Other`.

The rules live in the database and are edited in the app (the frontend's Rules page), so a new merchant
needs no redeploy:

- `GET /api/CategoryRules`: all rules in order, as `{id, keyword, category, position}` (positions run 0..n-1).
- `POST /api/CategoryRules` `{keyword, categoryId, position?}`: adds a rule at the end, or inserts it at
  `position`. Keywords are stored trimmed and upper-case, up to 100 characters, and unique (409 otherwise).
- `PUT /api/CategoryRules/{id}` `{keyword, categoryId}`, `DELETE /api/CategoryRules/{id}`.
- `POST /api/CategoryRules/{id}/Move` `{position}`: moves a rule (past the end means last); returns all rules.
- `POST /api/CategoryRules/Preview` `{keyword, categoryId, excludeTransactionId?}`: how many stored transactions
  would change category if the rule were added first and the rules re-applied, with up to five examples.

Changed rules apply to later imports; `POST /api/Transaction/ApplyRules` applies them to stored
transactions. `CategoryRules` in `import-rules.json` is only the initial set: the API copies it into the
database (one rule per keyword, in order) the first time it starts on a database, and never again, even after
every rule was deleted. The file names categories; a name means the default category first called that (renamed or
not), and rules for a category deleted in the app are left out. The CLI has no database, so it still categorises
with the file's rules, into the default categories.

## Budgets

A budget's `period` says which transactions count, by their date: `Total` (everything linked counts, e.g. a trip),
`Monthly` (the current month, so it starts over every month), `Yearly` (the current calendar year) or `Custom` (from
`startDate` to `endDate`, both days included; both are required for it and ignored for the other periods). "Current"
follows `Hestia:TimeZone`.

A budget with a period other than `Total` can also count spending by itself, with no linking, by **category**
(`categoryIds` on `POST`/`PUT`, returned as `categories`) or by **merchant** (`merchant`: part of the description,
ignoring case and runs of spaces as the rules do, so `no frills` counts every store of the chain, `NO  FRILLS #12` too). That is the period's spending as the reports count it
(`Spending` minus `Refund`, so transfers and ignored rows stay out), deleted transactions excluded, and transactions
linked to another budget left to that one. A transaction linked to the budget and also matching counts once.

A budget counts categories or a merchant, not both, and a `Total` budget can have neither (400). A category belongs to
one budget at most (409 naming the budget that has it; deleting a budget frees its categories). A merchant can be in
several budgets, e.g. "No Frills" a month and a year.

## Reports

Spending is every `Spending` transaction minus every `Refund`, whichever account it is on.
`GET /api/Reports/cash-flow` gives, per month of the current year: `income` (`Income` flows), `spending`, `net` (income
minus spending: what was left over, negative when more went out than came in) and `savingsChange` (money into savings
accounts minus money out of them, interest included; 0 when nothing is recorded on a savings account, which is not the
same as nothing being saved, so `net` is the number to read for "how much did I keep") and `invested` (money into
investments minus money out of them: the transfers of the investment accounts, and the principal of each GIC that leaves
or comes back to its cash account; buying and selling inside an account do not count). Money that goes from savings to
an investment lowers `savingsChange` and raises `invested`. A GIC that the statement of its own account shows too
counts once. A month is listed when something in it counts (income, spending or refunds, a savings account row, or
money into or out of an investment); a month of nothing but transfers and
ignored rows isn't a month. The averages (`averageMonthly…`) are over the finished months, or over the running one
while none is finished; `averagedMonths` and `averagesIncludeCurrentMonth` say which. Which month is running follows
`Hestia:TimeZone`.

`POST /api/Reports/breakdown` `{description?, categoryId?, accountId?, flow?, startDate?, endDate?, interval}` totals
what the transaction list's criteria pick (a merchant by part of its description, a category, or both; dates
inclusive) and spreads it over periods: `interval` is `Week` (from Monday), `Month` (the default), `Quarter` or `Year`.
It returns the count, spending, refunds and income; one entry per period from the first to the last (the first
matching transaction and today when no dates are given), empty ones included, with running totals; averages per
period over the finished ones; and the top 8 merchants, grouped by the category rule keyword that matched ("NO FRILLS"
for every store of the chain) or, as the review does, by the start of the description ("CORNER STORE" for
"SQ *CORNER STORE #12"), with `merchantCount` for all of them. More than 400 periods are charted by the
next longer interval that fits (the response's `interval` says which); 400 years, or an end before the start, is a 400.

`POST /api/Reports/merchants` takes the same criteria with `page` and `pageSize` (default 8) and pages through all of
those merchants, largest first, as a paginated list: page 1 is the breakdown's top 8.

### Recurring payments, the forecast, what no rule sorts, reviews

The recurring payments (`IFinanceQueries.GetRecurringAsync`; the Subscriptions and the Alerts module read them, and no
endpoint gives them) are payments that come again and again in the last two years of spending: a merchant
(its category rule's keyword, or the start of its description: "SQ *CORNER STORE #12" is "CORNER STORE") charged at a
steady interval (weekly, every two weeks, monthly, quarterly, yearly; three of every four intervals must fit, a missing
charge allowed) for a steady amount (within 15% for weekly ones, 35% for the rest, so weekly groceries don't pass). A
merchant billing several (an app store) is looked at price by price. Each has its `amount` (the latest for a fixed
price, the average of the last three when it varies, with `variableAmount`), `nextDate`, `monthlyCost` and
`yearlyCost`, a `priceChange` `{from, to, since}` when a fixed price changed with the latest charge, and a `status`:
`Active`, `Late` (past due, not by a whole period yet) or `Stopped` (listed for a year after the last charge). The
totals are of the active and late ones.

`GET /api/Reports/forecast` projects this month: what is `spent` so far, the recurring payments still due (`upcoming`),
and `dailyRate` (day-to-day spending a day over the last three complete months, recurring payments left out; this
month's pace before there is a complete month) for the days left. `usual` is the average of those months. Active
monthly and yearly budgets that count by category or merchant get a `projected` end too, at their own pace over those
months; ones that only count what is linked aren't projected.

`GET /api/Reports/uncategorised` lists the merchants whose spending was left in Other because no rule names them (not
picked by hand, not on a savings account), most transactions first, each with a `keyword` to make a rule of.

`GET /api/Reports/unmatched-transfers?includeChecked=` lists the transfers whose other side is missing: no row of the
same amount, in the other direction, on another account, at most `windowDays` (5) days apart. Each side has one
partner, the closest first, and the GIC rows that Finance adds are left out. A missing side points at a statement not
imported yet, a row that is no transfer (an e-Transfer to a friend, interest), or an account that Hestia doesn't track.
Each row is `recent` when the other side can still arrive, and can carry a `possibleMatch`: a row that fits but isn't
counted as a transfer (a card payment counted as spending, say). The net worth needs no pairing, since each account's
balance moves on its own; the list only helps to find what is missing. `PUT /api/Transaction/{id}/TransferChecked`
`{checked}` marks a transfer as checked (its other side is not in Hestia, and that is right) or takes the mark off; the
list leaves the checked ones out, counts them in `checkedCount`, and shows them with `includeChecked=true`.

`GET /api/Reports/review?year=&month=` looks back on a month (or a year, without `month`; the last complete month
without either) against the one before: spending and income, purchases, days without one (from the first transaction
stored, not before), every category with both periods' spending, the top 5 merchants, the biggest purchase, each month
of a year, the recurring payments as of today, and `earliest` (the first month with data). A period that hasn't started is a 400.

`POST /api/Transaction/Bulk` `{transactionIds, categoryId?, flow?, budgetId?, unlinkBudget?, addTagId?, removeTagId?}`
(up to 500) sets a category, flow or budget, or adds or removes a tag, on many at once, with the same rules as one by one: the category and flow are kept from the
rules, a flow only where it fits the direction (the others keep theirs, and `notes` say how many), and only an active
budget (409), moving any linked to another.

The dashboard's current month and year follow `Hestia:TimeZone` in `appsettings.json`
(IANA id, default `America/Toronto`; Docker: `TZ`). An unknown id stops the API at startup.

## GICs

A GIC (guaranteed investment certificate) is a principal at a fixed annual rate, from a start date to a maturity date.
Its terms are fixed, so the module calculates its value on each day. You do not enter balances for it.

- `GET /api/Gics`: all GICs, matured ones included, by maturity date (or the day a GIC was cashed). Each has its terms, the `accountName` and the
  `plan` of its account, and its amounts today: `status` (`Upcoming`, `Active`, `Matured`), `termDays`,
  `daysToMaturity`, `value`, `interestEarned`, `interestPaidOut`, `maturityValue`, `totalInterest`, `annualYield`.
- `POST /api/Gics` and `PUT /api/Gics/{id}` `{accountId, issuer, principal, rate, startDate, maturityDate, interest?,
  cashable?, note?, cashAccountId?, kind?}`: `rate` is the annual rate in percent (4.25), with at most 3 decimal places, from
  0 to 30. The maturity date is after the start date, at most 10 years later. The account is a savings or investment
  account (400 otherwise). `interest` is `CompoundAnnually` when left out. `cashAccountId` is the chequing or savings
  account that the money comes from and goes back to (400 on `cashAccountId` for another type or the holding account);
  see "The money in the cash account" below. Each GIC has `cashAccountId` and `cashAccountName`. `kind` is `Gic`
  (default), `TermDeposit`, or `Bond`: other fixed-income products with the same terms (a principal at a fixed rate
  to a maturity date) and the same rules. Only the kind is different: the screens name it, and a bond is not a
  deposit, so it is not in the CDIC report.
- `POST /api/Gics/{id}/cash-out` `{date?}`: a cashable GIC was cashed before its maturity (default: today). The day is
  after the start, before the maturity date, and not after today (400 on `date`). 409 for a GIC that is not cashable,
  that was cashed already, or that has a renewal (cash out first, then renew). The GIC keeps its `maturityDate`, and
  `cashedOn` is the day. From that day on, its term ends on `cashedOn`: its amounts, its status (`Matured`), its
  payments (the `Maturity` event is on that day, with the interest at the GIC rate up to it), its cash account rows
  ("GIC cashed early"), the net worth, the returns, the tax report, and its renewal (from `cashedOn` or later). An
  issuer can pay less interest for a cash out: change the rate if so. While it is cashed, the GIC stays cashable and
  `cashedOn` stays inside its term (400). `DELETE /api/Gics/{id}/cash-out` takes the cash out back (409 when its
  renewal starts before the maturity date).
- `DELETE /api/Gics/{id}`. An account that holds a GIC cannot be deleted (409).
- `POST /api/Gics/{id}/renew` with the body of a new GIC: adds the GIC that renews this one (the money goes into the
  new GIC at maturity). The new GIC starts on the maturity date of the renewed GIC or later (400 on `startDate`
  otherwise), so with the same day the net worth does not drop at maturity. A GIC has at most one renewal (409); a
  renewal can be renewed too. Each GIC has `renewedFromId` and `renewedToId`. The dates stay in order when one of the
  two is changed (400). When one of the two is deleted, the other stays without the link. A GIC with a renewal raises
  no "matures soon" alert: the decision is made.
- A task can link to a GIC (`Money.Gic`, see [tasks](tasks.md)), for example a reminder to renew or cash out a week
  before the maturity. A document can link to a GIC too (`Money.Gic`, see [documents](documents.md)): the
  certificate, the confirmation, or the renewal letter.
- The [search](search.md) finds GICs by issuer, note, or account name, and the [timeline](timeline.md) has the
  purchase and payments of each GIC without a cash account (a GIC with one has its rows in the transactions).
- `GET /api/Reports/gic-ladder`: the GICs that are not matured, as a ladder: `rungs` by maturity date, `count`,
  `totalPrincipal`, `totalValue`, `totalMaturityValue`, `totalInterest`, `averageRate` and `averageDaysToMaturity`
  (both weighted by principal), `nextMaturity`, and `years`: what matures in each calendar year from the first
  maturity to the last (a year without a maturity has zeros, so a chart shows the gaps).
- `GET /api/Reports/gic-events?from=&to=`: what the issuers pay from a day to a day (both included), by day then
  issuer. Each item has `gicId`, `issuer`, `accountId`, `accountName`, `date`, `kind`, and `amount`. `InterestPayment`
  is the interest of a period of a GIC that pays it out. `Maturity` is the principal with the interest that was not
  paid before. The payments of a GIC add up to its principal and its total interest. Without `from`: from today.
  Without `to`: to one year after the first day. The Calendar and the agenda of Today show these days.
- `GET /api/Reports/gic-tax?year=`: the GIC interest that is income of a calendar year (default: this year) by the
  Canadian rules (Income Tax Act, s. 12(3) and 12(4)). Interest that is paid out counts in the year it is paid. Other
  interest counts on each anniversary of the start (annual accrual) and at maturity, so a three-year compound GIC has
  income in each year, not only at the end. `taxableInterest` is the interest outside a registered plan (what the T5
  slips of the issuers show); `shelteredInterest` is the interest in a TFSA, RRSP or FHSA. `gics` lists each GIC with
  interest in the year, taxable ones first. The year is from 1900 to 2210 (400 otherwise). This is an estimate: an
  issuer can count days in another way.
- `GET /api/Reports/gic-insurance`: the GICs and term deposits that are not matured (no bonds), by issuer and registered plan, against the CDIC limit
  for each depositor, institution and category (`limit`: 100,000 dollars, or the one entered in `SavingsLimits`). Each group has `issuer`, `plan`, `count`,
  `value` today, `maturityValue` (the most that it holds), `overLimit` (the part above the limit, 0 within it),
  `nearLimit` (from 95% of the limit), and `gicIds`. Issuer names that differ only in case or spaces are one issuer, named as the largest GIC of the group spells it. The module does not know other deposits at
  an issuer, joint deposits, or whether an issuer is a CDIC member (a credit union has provincial insurance).
- `POST /api/Gics/ladder-preview` `{amount, startDate?, interest?, rungs: [{years, rate}]}`: a ladder to try before
  you buy. It splits the amount equally over the rungs (1 to 20 rungs of 1 to 10 years), and answers each rung with
  its maturity date and maturity value, the totals, and the years. It stores nothing; the read-only token can call it.

### Interest rules

The rate is the annual rate. A part of a year counts by its days over 365 (`GicCalculator`).

| `interest` | Rule |
| --- | --- |
| `Simple` | principal x rate x days / 365, paid with the principal at maturity. |
| `CompoundAnnually`, `CompoundSemiAnnually`, `CompoundMonthly` | At the end of each period (a year, six months, a month, counted from the start date), the interest of the period joins the value. Inside a period, the interest is simple on the value at its start, at most the interest of the whole period (so the value never falls when a period of 184 days ends). |
| `PaidMonthly`, `PaidAnnually` | At the end of each period the issuer pays principal x rate / periods per year. The value is the principal and the simple interest since the last payment. The interest of the last period comes with the principal. |

`annualYield` is the effective annual yield: above the rate only when the interest compounds more than once a year.
From the maturity date on, a GIC is `Matured`: its amounts stay the ones of the maturity date. Issuers can use other
day-count rules, so a value can differ from the statement of the issuer by some cents.

**In the net worth.** A GIC counts in `GET /api/Reports/net-worth` from its start date to the day before its maturity
date, at its value of that day (on the maturity date the issuer pays it out, and the money is cash from then on):

- In a **savings** account, the balance is the cash, so the GICs are added to it.
- In an **investment** account, the balance entered is the value of all that the account holds, so the GICs are in it
  already and are not added.
- An account **without a balance** entered is worth its GICs. An account with balances is not known on a day that no
  balance reaches, also when it holds a GIC then (a part of its value would read as a jump at the first balance).
- At the maturity date the GIC leaves the net worth. In a savings account the payment of the issuer is a transaction,
  so an imported statement brings the money back as cash. Without statements, enter the new balance.

Each account of the report has `gics` (the value today of the GICs it holds, or null) and `gicsInBalance` (true when
they are in the balance already). `gics` of the report is the total of those in `assets`: a part, not an addition.

### The money in the cash account

With a cash account, Finance adds the money of the GIC to that account as transactions, up to today (`GicCash`):

- the purchase on the start date: the principal out, a `Transfer`;
- each interest payment of a GIC that pays its interest: the amount in, `Income`;
- the maturity: the principal in (`Transfer`) and the last interest (`Income`), two rows on the maturity date;
- a renewal moves the money from GIC to GIC: no maturity row for the renewed GIC and no purchase for the renewal. When
  the renewal takes more than the maturity value, the difference goes out ("GIC renewal top-up"); when less, it comes
  in ("GIC renewal cash out"). A renewal without a cash account still gives the money that it does not take back to the
  cash account of the renewed GIC; it takes no top-up from there.

The rows have `gicId`, their flow is locked, and their hash starts with `gic:`. A change to a GIC (add, edit, renew,
delete) brings its rows up to date in the same database transaction. A worker adds the payments whose day has come:
after `Finance:GicCash:FirstDelay` (1 minute) from the start, then every `Finance:GicCash:Interval` (1 hour). A row
that a person deletes stays deleted, and a description that a person writes stays. Deleting the GIC removes its rows.

A statement row is the same money when it is in the cash account, has the same amount and direction as a payment (for
the maturity, principal and interest together), and is at most 5 days from it. The import adds it hidden, with the
`gicId`, and the GIC rows take its date: the money counts once, and the next import of the statement does not add it
again. The import result says how many rows were such payments (`gicPayments`, part of `added`). A statement row that
was there before the GIC got its cash account is hidden the same way. Restore the statement row to keep both; deleting
the GIC (or a new date or amount) brings the statement row back.

**Alerts.** A GIC that is held and matures in 30 days or fewer raises the alert `money.gic-maturing.<id>` ("matures on
… and pays …"); in 7 days or fewer it is a warning. The rule is in the Alerts module (see [Alerts](alerts.md)). A change
of a GIC publishes no finance event, so the alert follows at the next timed check (15 minutes) or refresh. A group of GICs (one issuer, one plan) whose maturity value is above the CDIC limit raises the warning
`money.gic-insurance.<plan>.<issuer>` ("Over the CDIC limit").

### Returns and inflation

`GET /api/Reports/gic-returns` answers what the GICs earned a year, before and after inflation, for all GICs together
(`total`) and for each GIC that is bought (`gics`, by maturity date). A GIC that starts after today is not in it.

- **Nominal** (`nominal`): the XIRR of the money of the GICs. The money in is the principal on the start date. The money
  out is each payment of the issuer up to today and, for a GIC that is active, what it is worth today. The maturity of
  a GIC and the purchase of its renewal on the same day add up, so the total follows the money through a renewal.
- **Real** (`real`): the same XIRR with each amount in the money of the last day: amount x CPI of the last day / CPI of
  the month of the amount. `inflation` is the inflation a year of the same time: (1 + nominal) / (1 + real) - 1.
- `from` is the first day of the money and `to` the last (the maturity date, or today). The rates are in percent a year
  with 2 decimals. `nominal` is null when the time is shorter than a day; `real` and `inflation` are null when the time
  starts before the first month with a CPI value. A month without a value uses the value of the last month before it:
  the CPI of a month comes out some weeks after it. `inflationTo` is the last month with a CPI value.

**The CPI.** The module keeps the total Consumer Price Index of Canada (Statistics Canada, not seasonally adjusted,
2002 = 100) by month in `finance.PriceIndexes`. It reads the series `V41690973` from the Valet API of the Bank of Canada
(`https://www.bankofcanada.ca/valet/observations/V41690973/json`) two minutes after the host starts, then each day, and
one hour after a read that failed. The host must reach `www.bankofcanada.ca`. The series starts in January 1995.

- `GET /api/Inflation`: `source`, `series`, `lastMonth`, `annualRate` (the inflation of the 12 months to the last month,
  in percent with 1 decimal), `lastRefresh` and `lastError` (the last read since the host started), and `months`
  (newest first: `month`, `value`, `manual`, `annualRate`).
- `POST /api/Inflation/refresh`: reads the Bank of Canada now and answers like `GET`. When the read fails, `lastError`
  says why and the stored months stay.
- `PUT /api/Inflation/{month}` `{value}`: enters the CPI of a month that the bank has not published, or of a month
  before 1995 (`month` is a day of the month, for example `2026-11-01`, from 1900 to this month; `value` is from 1 to
  10,000). A month of the bank cannot be changed (409). A value of the bank above 10,000 is left out. When the bank publishes the month, its value replaces the value entered.
- `DELETE /api/Inflation/{month}`: deletes a value entered by hand (409 for a value of the bank, 404 without a value).

Settings (`Finance:Inflation`): `Enabled` (default `true`; `false` stops the daily read, the refresh endpoint still
reads), `BaseAddress`, `Series`, `From` (default `1995-01-01`), `FirstDelay` (2 minutes), `Interval` (1 day),
`RetryDelay` (1 hour), and `Timeout` (30 seconds).

## Savings goals

A savings goal is an amount to have on a purchase date, with one deposit a month. The module makes a GIC plan for it:
what to buy with each deposit, in which account, and what there is on the purchase date. It buys nothing. The plan is an
estimate and not advice. `GoalPlanner` has the rules.

- `GET /api/Goals`: all goals by purchase date, archived ones too, each with the totals of its plan and `missing`.
  `POST /api/Goals` and `PUT /api/Goals/{id}` `{name, targetAmount, purchaseDate, monthlyDeposit, firstDepositDate,
  startAmount?, issuer, bufferDays?, firstHome?, archived?}`. `issuer` is the bank whose rates the plan uses. `bufferDays`
  (5 by default) is how many business days before the purchase a GIC must mature. A goal is archived, not deleted.
- `GET /api/Goals/{id}/plan`: the plan today. `nextSteps` is the next purchase (one row for each account), `steps` has all
  GICs, and `extraMonthlyDeposit` and `laterPurchaseDate` are two ways to close the gap. Nothing is stored.
- `POST /api/Goals/{id}/gics` with the body of a new GIC records a GIC that was bought. `PUT /api/Gics/{id}/goal`
  `{goalId?}` does it for a GIC that is there already, or takes it off. 400 when the GIC matures after the purchase date,
  for an RRSP, and for an FHSA when the goal is not a first home. Each GIC has `goalId`; a renewal stays in the goal.
- `GET /api/Goals/{id}/versions` and `/versions/{versionId}`: the plans that were kept. A change to a goal, a rate, the
  profile, a limit, or a GIC of a goal keeps the new plan when it is different. `calculationId` is a hash of the inputs
  and the results: the same plan has the same id.
- `GET /api/SavingsRates`, `PUT` `{issuer, effectiveDate?, source?, rates: [{termMonths, rate}]}`, `DELETE /{id}`: the
  rates that you enter. `termMonths` is 3, 6, 9, 12, 24, 36, 48 or 60, or 0 for the notice account. The newest day counts.
- `GET`/`PUT /api/SavingsProfile` `{marginalTaxRate?, fhsaDeposits?}`. `fhsaDeposits` is all that went into an FHSA
  before this year; it is asked again each year.
- `GET /api/SavingsLimits`, `PUT /api/SavingsLimits/{year}` `{fhsa, tfsa, depositInsurance}`. A year that is not entered
  uses the last known one (`assumed`), and the plan says so.

**A missing value is never a guess.** `missing` names it. With `stopsThePlan` (a rate, or the contribution room of this
year), there are no totals. Without the marginal tax rate, only the figures after tax are missing.

### The rules of a plan

- Each deposit is its own GIC, with the longest term that matures in time. Then the money is in the notice account
  (simple interest) until the purchase. A deposit without time for a GIC goes to the notice account.
- A planned term counts in months: compound interest for full years, simple interest for a part of a year. A real GIC
  counts by days, as above. Each value is rounded to the cent one time.
- The FHSA is filled first (`firstHome` only), then the TFSA, then accounts outside a plan. A deposit that does not fit is
  split. A plan without an account in Hestia is not used. All goals share the room: the earlier deposit goes first.
- The room of this year is the one entered in the accounts, less the transfers into them (or the GICs of the goals, when
  these are more). On January 1 the limit of the new year is added. The FHSA takes over at most one year of room, up to
  the lifetime limit of 40,000 dollars. A withdrawal from a TFSA does not add room in the plan.
- A real GIC takes the place of the oldest deposits up to its start. A past deposit that had time for a GIC and has none
  does not count, with a warning.
- The tax is the interest outside a registered plan x the marginal tax rate, taken off at the end.
- `insurance` has what each bank holds in each category on the purchase date, with all goals and the other GICs. From 95%
  of the limit there is a warning. The plan does not change the bank itself.
- Rates of more than 7 days old give a warning.

## CLI

`tools/Finance.Cli` makes charts and an Excel report from statement files, without the database. Put
`cibc_credit.csv`, `cibc_debit.csv` and `cibc_savings.csv` in `tools/Finance.Cli/Files/CIBC/` (git-ignored), then
`dotnet run --project tools/Finance.Cli`. The results go to `Results/` next to the binary.

## In the host

```
client ──Tailscale HTTPS──> nginx (frontend) ──/api──> hestia-api:8080 (all modules, one database)
```

- **Same API.** The endpoints keep their paths and answers: `/api/Accounts`, `/api/Budget`, `/api/Categories`,
  `/api/CategoryRules`, `/api/FlowRules`, `/api/Reports`, `/api/Tags`, `/api/Transaction`. They are minimal APIs
  (`Endpoints/`), and they are in the OpenAPI document of the host (tag `Finance`).
- **Validation.** `InputValidationFilter` checks the data annotations of each request body. A failed check is a 400
  validation problem; its keys are the property names.
- **Internals.** One project has the layers as namespaces (`Hestia.Modules.Finance.Domain`, `.Application`,
  `.Infrastructure`, `.Endpoints`). The `.Contracts` project has the DTOs, the enums, the events, and
  `IFinanceQueries`. The services and the repositories are the ones of the old service.
- **Other modules** read finance data only through `IFinanceQueries`: a direct call in the same process. A failed
  query is an exception. Today, Alerts, Search, and Timeline catch it and mark Money as failed. A link check answers 500.
- **Sign-in.** The fallback policy of the host protects the endpoints, as every endpoint. The read-only token can
  call the GET endpoints and the endpoints with `.ReadOnlyQuery()`.
- **Events.** The module raises its events on its DbContext, with the durable outbox (`finance.EventOutbox`).
- **Database.** The tables are in the schema `finance` of the Hestia database, with one migration (`InitialCreate`).
  The nightly Hestia backup holds them.

## Move the data from the old finance database (one time)

`scripts/migrate-finance-data.sql` copies the rows of the old database (`FinanceDb`, schema `public`) into the schema
`finance`. It runs in one transaction and stops when a check fails: unknown tables, different columns, data that is
already in `finance`, or a different row count after the copy. Keep a dump of both databases first.

1. Make a dump of both databases (`backup.sh once` in each project).
2. Stop the old finance API, the frontend, and `hestia-api`.
3. If the account is not in Hestia yet, import it (see [Sign-in](sign-in.md#move-the-account-from-the-old-finance-database-one-time)).
4. Start the new `hestia-api` one time. It makes the schema `finance`. Then stop it.
5. Copy the old tables into the schema `public` of the Hestia database:

   ```bash
   docker exec postgres-db pg_dump -U postgres --schema=public --no-owner --no-privileges -d FinanceDb \
     | sed '/^CREATE SCHEMA public;$/d' > finance.sql
   docker exec -i hestia-db psql -U postgres -v ON_ERROR_STOP=1 --single-transaction -d Hestia < finance.sql
   ```

6. Run the script: `docker exec -i hestia-db psql -U postgres -v ON_ERROR_STOP=1 -d Hestia < scripts/migrate-finance-data.sql`.
   It prints the row count of each table, and drops the old tables from `public`.
7. Start `hestia-api`, then the frontend (`API_UPSTREAM=http://hestia-api:8080`, network `hestia`).
8. Check the Money pages. Then remove the old finance project: its containers, its backup job, and RabbitMQ.
   Delete `finance.sql`: it holds all transactions.
