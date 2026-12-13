-- Moves the data of the old finance service (PersonalFinanceInsightsBackend, its own database) into the schema
-- "finance" of the Hestia database. Run it once, when you change to the Hestia host that has the Finance module.
--
-- Before you run it:
--   1. Stop the old finance API, and stop hestia-api.
--   2. Start the new hestia-api one time, then stop it. It creates the schema "finance" (with the default rows).
--   3. Dump the old finance database, and restore the dump into the Hestia database. The old tables arrive in the
--      schema "public", which Hestia does not use:
--        pg_dump --schema=public --no-owner --no-privileges -U <user> -d FinanceDb \
--          | sed '/^CREATE SCHEMA public;$/d' > finance.sql
--        psql -v ON_ERROR_STOP=1 --single-transaction -U <user> -d Hestia -f finance.sql
--      (The sed command removes the line that creates "public": the Hestia database has that schema already.)
--   4. Run this script on the Hestia database:
--        psql -v ON_ERROR_STOP=1 -U <user> -d Hestia -f migrate-finance-data.sql
--   5. Start hestia-api.
--
-- The script is one transaction. It stops, and changes nothing, when:
--   - the old tables are not in "public", or the schema "finance" does not exist;
--   - the schema "finance" already has transactions, budgets, GICs, or events that wait (it does not overwrite data);
--   - a finance table is not in the list below, or an old table and its new table do not have the same columns.
-- At the end it deletes the old tables from "public": the finance tables, and the old sign-in tables (AspNet*,
-- UserSessions, DataProtectionKeys), which Hestia does not use. Hestia has its own accounts (schema "identity").
\set ON_ERROR_STOP on
BEGIN;

DO $migration$
DECLARE
  -- A table comes after the tables that its foreign keys use.
  finance_tables constant text[] := ARRAY[
    'Accounts', 'Categories', 'Tags', 'Budgets', 'BudgetCategory', 'CategoryRules', 'FlowRules', 'SeedMarkers',
    'Transactions', 'TransactionTags', 'AccountBalances'];
  -- Tables of the new schema that have no old table.
  new_only constant text[] := ARRAY['__EFMigrationsHistory', 'EventOutbox', 'EventInbox', 'Gics'];
  -- New tables with a foreign key to a moved table: they are emptied with it (they have no rows before the move).
  new_with_keys constant text[] := ARRAY['Gics'];
  -- Old tables that are not moved.
  old_only constant text[] := ARRAY[
    'AspNetRoleClaims', 'AspNetUserClaims', 'AspNetUserLogins', 'AspNetUserRoles', 'AspNetUserTokens', 'AspNetRoles',
    'AspNetUsers', 'UserSessions', 'DataProtectionKeys', '__EFMigrationsHistory'];
  name text;
  columns text;
  different text;
  old_rows bigint;
  new_rows bigint;
BEGIN
  IF to_regclass('public."Transactions"') IS NULL THEN
    RAISE EXCEPTION 'The old finance tables are not in the schema "public". Restore the dump of the old finance database first.';
  END IF;
  IF to_regclass('finance."Transactions"') IS NULL THEN
    RAISE EXCEPTION 'The schema "finance" does not exist. Start the new hestia-api one time first.';
  END IF;

  SELECT string_agg(tablename, ', ') INTO different
  FROM pg_tables
  WHERE schemaname = 'finance' AND NOT (tablename = ANY (finance_tables)) AND NOT (tablename = ANY (new_only));
  IF different IS NOT NULL THEN
    RAISE EXCEPTION 'The schema "finance" has tables that this script does not know: %. Update the script.', different;
  END IF;

  EXECUTE 'SELECT (SELECT count(*) FROM finance."Transactions") + (SELECT count(*) FROM finance."Budgets") + (SELECT count(*) FROM finance."EventOutbox") + (SELECT count(*) FROM finance."Gics")'
    INTO new_rows;
  IF new_rows > 0 THEN
    RAISE EXCEPTION 'The schema "finance" already has data (transactions, budgets, GICs, or events that wait). The script does not overwrite it.';
  END IF;

  -- Each old table must have the same columns as its new table (name and type).
  FOREACH name IN ARRAY finance_tables LOOP
    SELECT string_agg(format('%s (%s)', coalesce(o.column_name, n.column_name),
             CASE WHEN o.column_name IS NULL THEN 'only new' WHEN n.column_name IS NULL THEN 'only old' ELSE 'type' END), ', ')
      INTO different
    FROM (SELECT column_name, udt_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = name) o
    FULL JOIN (SELECT column_name, udt_name FROM information_schema.columns WHERE table_schema = 'finance' AND table_name = name) n
      USING (column_name)
    WHERE o.column_name IS NULL OR n.column_name IS NULL OR o.udt_name <> n.udt_name;
    IF different IS NOT NULL THEN
      RAISE EXCEPTION 'Table "%": the old and the new columns are different: %. Apply all migrations of the old finance service first (its last version), then dump again.', name, different;
    END IF;
  END LOOP;

  -- The default rows and the initial rules of the new schema go: the old data has its own.
  EXECUTE (SELECT 'TRUNCATE ' || string_agg(format('finance.%I', t), ', ') FROM unnest(finance_tables || new_with_keys) AS t);

  FOREACH name IN ARRAY finance_tables LOOP
    SELECT string_agg(quote_ident(column_name), ', ' ORDER BY ordinal_position) INTO columns
    FROM information_schema.columns WHERE table_schema = 'finance' AND table_name = name;
    EXECUTE format('INSERT INTO finance.%I (%s) SELECT %s FROM public.%I', name, columns, columns, name);
    EXECUTE format('SELECT count(*) FROM public.%I', name) INTO old_rows;
    EXECUTE format('SELECT count(*) FROM finance.%I', name) INTO new_rows;
    IF old_rows <> new_rows THEN
      RAISE EXCEPTION 'Table "%": % old rows, but % new rows.', name, old_rows, new_rows;
    END IF;
    RAISE NOTICE 'finance."%": % rows', name, new_rows;
  END LOOP;

  -- The old tables go. Other tables in "public" stay.
  FOREACH name IN ARRAY finance_tables || old_only LOOP
    EXECUTE format('DROP TABLE IF EXISTS public.%I CASCADE', name);
  END LOOP;
END
$migration$;

COMMIT;
