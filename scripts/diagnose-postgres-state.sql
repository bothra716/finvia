-- Read-only diagnostic report for finvia_test / finvia_restore_check.
-- Safe to run against any database; executes inside a READ ONLY transaction and modifies nothing.
--
-- Example usage (run by owner/DBA against finvia_test and finvia_restore_check to compare):
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 -f scripts/diagnose-postgres-state.sql
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_restore_check -v ON_ERROR_STOP=1 -f scripts/diagnose-postgres-state.sql

\set ON_ERROR_STOP on
\pset pager off

BEGIN READ ONLY;

\echo '=== 1. Database and role identity ==='
SELECT
    current_database() AS database_name,
    current_user AS current_role,
    session_user AS session_role,
    now() AT TIME ZONE 'UTC' AS checked_at_utc;

SELECT
    r.rolname,
    r.rolsuper,
    r.rolcreatedb,
    r.rolcreaterole,
    r.rolbypassrls,
    r.rolcanlogin
FROM pg_roles r
WHERE r.rolname IN ('finvia_owner', 'finvia_app', 'finvia_test', current_user)
ORDER BY r.rolname;

\echo '=== 2. Table and function ownership in schema public ==='
SELECT
    c.relname AS table_name,
    pg_get_userbyid(c.relowner) AS owner,
    c.relrowsecurity AS rls_enabled,
    c.relforcerowsecurity AS rls_forced
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
ORDER BY c.relname;

SELECT
    p.oid::regprocedure::text AS function_signature,
    pg_get_userbyid(p.proowner) AS owner,
    has_function_privilege('finvia_app', p.oid, 'EXECUTE') AS app_execute,
    has_function_privilege('finvia_owner', p.oid, 'EXECUTE') AS owner_execute
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'public'
ORDER BY p.proname;

\echo '=== 3. Effective finvia_app privileges (schema and per-table) ==='
SELECT
    has_schema_privilege('finvia_app', 'public', 'USAGE') AS app_schema_usage,
    has_schema_privilege('finvia_app', 'public', 'CREATE') AS app_schema_create;

SELECT
    c.relname AS table_name,
    has_table_privilege('finvia_app', c.oid, 'SELECT') AS app_select,
    has_table_privilege('finvia_app', c.oid, 'INSERT') AS app_insert,
    has_table_privilege('finvia_app', c.oid, 'UPDATE') AS app_update,
    has_table_privilege('finvia_app', c.oid, 'DELETE') AS app_delete,
    has_table_privilege('finvia_app', c.oid, 'TRUNCATE') AS app_truncate,
    has_table_privilege('finvia_app', c.oid, 'REFERENCES') AS app_references,
    has_table_privilege('finvia_app', c.oid, 'TRIGGER') AS app_trigger
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
ORDER BY c.relname;

\echo '=== 4. RLS policy inventory ==='
SELECT
    tablename,
    policyname,
    permissive,
    cmd,
    roles::text AS roles,
    qual,
    with_check
FROM pg_policies
WHERE schemaname = 'public'
ORDER BY tablename, policyname;

\echo '=== 5. Applied EF Core migrations ==='
SELECT "MigrationId", "ProductVersion"
FROM "__EFMigrationsHistory"
ORDER BY "MigrationId";

\echo '=== 6. Record counts (exact when BYPASSRLS/superuser, plus pg_stat_user_tables estimates) ==='
SELECT
    relname AS table_name,
    n_live_tup AS estimated_live_rows,
    n_dead_tup AS estimated_dead_rows
FROM pg_stat_user_tables
WHERE schemaname = 'public'
  AND relname IN ('plt_company', 'plt_audit_event', 'plt_audit_checkpoint', 'sec_user', 'sec_session', 'plt_command_idempotency')
ORDER BY relname;

DO $counts$
DECLARE
    can_bypass boolean;
    c_company bigint;
    c_audit bigint;
    c_checkpoint bigint;
    c_user bigint;
    c_session bigint;
BEGIN
    SELECT (rolsuper OR rolbypassrls) INTO can_bypass
    FROM pg_roles WHERE rolname = current_user;

    SELECT count(*) INTO c_user FROM public.sec_user;

    IF can_bypass THEN
        SELECT count(*) INTO c_company FROM public.plt_company;
        SELECT count(*) INTO c_audit FROM public.plt_audit_event;
        SELECT count(*) INTO c_checkpoint FROM public.plt_audit_checkpoint;
        SELECT count(*) INTO c_session FROM public.sec_session;
        RAISE NOTICE 'Exact counts (BYPASSRLS/superuser): plt_company=%, plt_audit_event=%, plt_audit_checkpoint=%, sec_user=%, sec_session=%',
            c_company, c_audit, c_checkpoint, c_user, c_session;
    ELSE
        RAISE NOTICE 'Exact count (non-RLS table): sec_user=%. Connect as postgres for cross-tenant exact counts on RLS tables.', c_user;
    END IF;
END
$counts$;

COMMIT;
