-- Idempotent, transactional grant-repair script for an already-separated finvia_test database.
-- Restores the exact per-table privilege matrix for finvia_app without changing role attributes,
-- transferring ownership, adding blanket grants, or granting migration-history access.
--
-- Usage (owner/admin only, after assessing data preservation):
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 -f scripts/repair-postgres-grants.sql

\set ON_ERROR_STOP on
\connect finvia_test

DO $preconditions$
DECLARE
    approved constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
    missing text;
    stray text;
    wrong_owner text;
    function_owner text;
BEGIN
    IF current_database() <> 'finvia_test' THEN
        RAISE EXCEPTION 'refusing: connected to %, expected finvia_test', current_database();
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_owner')
       OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_app') THEN
        RAISE EXCEPTION 'refusing: finvia_owner and finvia_app must already exist';
    END IF;

    SELECT string_agg(name, ', ' ORDER BY name) INTO missing
    FROM unnest(approved) AS name
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = name);
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'refusing: missing approved tables (%)', missing;
    END IF;

    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'S') AND c.relname <> ALL (approved);
    IF stray IS NOT NULL THEN
        RAISE EXCEPTION 'refusing: unexpected relations in schema public (%)', stray;
    END IF;

    SELECT string_agg(format('%s (%s)', c.relname, pg_get_userbyid(c.relowner)), ', ' ORDER BY c.relname)
    INTO wrong_owner
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = ANY (approved)
      AND pg_get_userbyid(c.relowner) <> 'finvia_owner';
    IF wrong_owner IS NOT NULL THEN
        RAISE EXCEPTION 'refusing: tables not owned by finvia_owner (%)', wrong_owner;
    END IF;

    SELECT pg_get_userbyid(p.proowner) INTO function_owner
    FROM pg_proc p
    JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()';
    IF function_owner IS DISTINCT FROM 'finvia_owner' THEN
        RAISE EXCEPTION 'refusing: plt_audit_event_append_only() owner is %, expected finvia_owner', coalesce(function_owner, '<missing>');
    END IF;
END
$preconditions$;

BEGIN;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO finvia_owner, finvia_app;
GRANT CREATE ON SCHEMA public TO finvia_owner;
REVOKE CREATE ON SCHEMA public FROM finvia_app;

REVOKE ALL ON TABLE
    public.plt_company,
    public.plt_company_period,
    public.plt_audit_event,
    public.plt_audit_chain,
    public.plt_audit_checkpoint,
    public.plt_outbox,
    public.plt_command_idempotency,
    public.plt_sequence,
    public.plt_statutory_parameter,
    public.plt_statutory_domain_record,
    public.sec_role,
    public.sec_role_permission,
    public.sec_user,
    public.sec_user_role,
    public.sec_session,
    public."__EFMigrationsHistory"
FROM PUBLIC, finvia_app;

GRANT SELECT, INSERT, UPDATE ON
    public.plt_company,
    public.plt_company_period,
    public.plt_statutory_parameter,
    public.plt_statutory_domain_record,
    public.sec_role,
    public.sec_role_permission,
    public.sec_user,
    public.sec_user_role,
    public.sec_session,
    public.plt_sequence,
    public.plt_command_idempotency,
    public.plt_outbox,
    public.plt_audit_chain
TO finvia_app;

GRANT SELECT, INSERT ON
    public.plt_audit_event,
    public.plt_audit_checkpoint
TO finvia_app;

REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plt_audit_event_append_only() TO finvia_app, finvia_owner;

REVOKE ALL ON DATABASE finvia_test FROM PUBLIC;
GRANT CONNECT ON DATABASE finvia_test TO finvia_owner, finvia_app;

-- Postcondition assertions before COMMIT
DO $assert_postconditions$
DECLARE
    amendable constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        'plt_sequence', 'plt_command_idempotency', 'plt_outbox', 'plt_audit_chain'
    ];
    append_only constant text[] := ARRAY['plt_audit_event', 'plt_audit_checkpoint'];
    tenant constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user_role', 'sec_session'
    ];
    tbl text;
    offender text;
    bad int;
BEGIN
    FOREACH tbl IN ARRAY amendable LOOP
        IF NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'SELECT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'INSERT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'UPDATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'DELETE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'TRUNCATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'REFERENCES')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'TRIGGER') THEN
            RAISE EXCEPTION 'assertion failed: unexpected finvia_app privileges on %', tbl;
        END IF;
    END LOOP;

    FOREACH tbl IN ARRAY append_only LOOP
        IF NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'SELECT')
           OR NOT has_table_privilege('finvia_app', format('public.%I', tbl), 'INSERT')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'UPDATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'DELETE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'TRUNCATE')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'REFERENCES')
           OR has_table_privilege('finvia_app', format('public.%I', tbl), 'TRIGGER') THEN
            RAISE EXCEPTION 'assertion failed: unexpected finvia_app privileges on append-only table %', tbl;
        END IF;
    END LOOP;

    IF has_table_privilege('finvia_app', 'public."__EFMigrationsHistory"', 'SELECT')
       OR has_table_privilege('finvia_app', 'public."__EFMigrationsHistory"', 'INSERT')
       OR has_table_privilege('finvia_app', 'public."__EFMigrationsHistory"', 'UPDATE')
       OR has_table_privilege('finvia_app', 'public."__EFMigrationsHistory"', 'DELETE') THEN
        RAISE EXCEPTION 'assertion failed: finvia_app has privileges on __EFMigrationsHistory';
    END IF;

    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = ANY (tenant)
      AND (NOT c.relrowsecurity OR NOT c.relforcerowsecurity OR pg_get_userbyid(c.relowner) <> 'finvia_owner');
    IF offender IS NOT NULL THEN
        RAISE EXCEPTION 'assertion failed: RLS/FORCE RLS or owner wrong on (%)', offender;
    END IF;

    SELECT count(*) INTO bad FROM pg_roles
    WHERE rolname IN ('finvia_owner', 'finvia_app')
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication);
    IF bad > 0 THEN
        RAISE EXCEPTION 'assertion failed: role holds elevated privileges';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_default_acl) THEN
        RAISE EXCEPTION 'assertion failed: ALTER DEFAULT PRIVILEGES detected';
    END IF;
END
$assert_postconditions$;

COMMIT;
