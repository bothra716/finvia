-- Separate the schema owner from the application runtime role
-- (08-ARCHITECTURE-DECISIONS-ADDENDUM §2.3, layer 5 "Privilege").
--
-- Run ONCE, as an administrator, against the existing finvia_test database. No row is touched, no
-- existing password is reset and no authentication setting is changed.
--
-- Step 1 — run this file. It takes no password arguments, so nothing secret can reach a shell history,
--          a process list or a log:
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 ^
--        -f scripts/provision-postgres-roles.sql
--
-- Step 2 — set the two passwords interactively. \password prompts twice without echo and never puts
--          the value in the command line or in the server log:
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test
--   finvia_test=# \password finvia_owner
--   finvia_test=# \password finvia_app
--
-- The script creates both roles without a password, so until step 2 they cannot log in at all.
--
-- Structure, and why each part is where it is:
--   1. PRECONDITIONS (section 1, outside the transaction, read-only). Refuse anything unexpected before
--      a single change is made: the wrong database, an existing role, an object outside the approved
--      list, a missing table, a missing or altered function, an unexpected sequence or function.
--   2. ONE TRANSACTION (sections 2 to 8). Role creation, membership removal, ownership, grants, revokes
--      and every assertion. Nothing here is outside BEGIN: a failure anywhere rolls back all of it,
--      including the roles, so there is no partially provisioned installation and no window in which a
--      role exists without its intended privileges.
--   3. NO BLANKET STATEMENTS. No ALL TABLES, no ALL SEQUENCES, no catalogue loops that would apply to
--      objects added later. Every object is named: sixteen tables and one function, by signature.
--   4. NO DEFAULT PRIVILEGES. There is no ALTER DEFAULT PRIVILEGES, and section 7 asserts none exists.
--      A future table receives its grants in the migration that creates it; the provisioning script is
--      not the mechanism that keeps the runtime working after a schema change.
--   5. NO SEQUENCES. The PostgreSQL provider configures identity-by-default, but no mapped column uses
--      it, so schema public holds no sequences and the runtime needs no sequence grant. Section 1
--      refuses the run if a sequence appears, so a future identity column cannot silently leave the
--      runtime unable to insert: it fails here, by name, before provisioning.
--   6. ASSERTIONS, NOT PRINTS. Section 7 evaluates the full effective permission matrix with
--      has_table_privilege for both roles over every table and all seven table privileges, and raises on
--      the first mismatch. Nothing depends on a human reading a catalogue dump.
--
-- This script is one-shot: if either new role already exists it refuses and changes nothing.

\set ON_ERROR_STOP on

-- Step 0. Be connected to the intended database before touching anything, and prove it.
\connect finvia_test

DO $connected$
BEGIN
    IF current_database() <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: connected to %s, not finvia_test', current_database());
    END IF;
END
$connected$;

-- ===================================================================================================
-- 1. Preconditions. Read-only; nothing has been changed yet.
-- ===================================================================================================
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
    function_owner text;
    sequence_names text;
    function_names text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: the current schema-owning role finvia_test does not exist; this script migrates an existing installation and does not build a new one';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('finvia_owner', 'finvia_app')) THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: finvia_owner or finvia_app already exists; this script is one-shot and never alters an existing role or resets its password';
    END IF;

    -- Every expected table must exist. A missing table means the migrations are not at the version this
    -- script was written for, and moving ownership for a table that is not there would be a silent no-op.
    SELECT string_agg(name, ', ' ORDER BY name) INTO missing
    FROM unnest(approved) AS name
    WHERE NOT EXISTS (
        SELECT 1
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = name);

    IF missing IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: expected tables are missing from schema public (%s); run the migrations first',
            missing);
    END IF;

    -- Nothing owned by finvia_test may live outside schema public, except PostgreSQL-managed internal
    -- TOAST tables (relkind = 't') and their TOAST indexes (relkind = 'i') in pg_toast that belong to
    -- an approved public table.
    SELECT string_agg(format('%s.%s', n.nspname, c.relname), ', ' ORDER BY c.relname) INTO stray
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE pg_get_userbyid(c.relowner) = 'finvia_test'
      AND n.nspname <> 'public'
      AND NOT (
          n.nspname = 'pg_toast'
          AND (
              (c.relkind = 't' AND EXISTS (
                  SELECT 1
                  FROM pg_class p
                  JOIN pg_namespace pn ON pn.oid = p.relnamespace
                  WHERE pn.nspname = 'public'
                    AND p.relkind = 'r'
                    AND p.relname = ANY (approved)
                    AND p.reltoastrelid = c.oid))
              OR
              (c.relkind = 'i' AND EXISTS (
                  SELECT 1
                  FROM pg_index ix
                  JOIN pg_class p ON p.reltoastrelid = ix.indrelid
                  JOIN pg_namespace pn ON pn.oid = p.relnamespace
                  WHERE ix.indexrelid = c.oid
                    AND pn.nspname = 'public'
                    AND p.relkind = 'r'
                    AND p.relname = ANY (approved)))
          )
      );

    IF stray IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: finvia_test owns objects outside schema public (%s); review them first', stray);
    END IF;

    -- Schema public must hold exactly the approved tables: no extra object changes hands, and a table
    -- added after this script was written is refused rather than left ungranted.
    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
      AND c.relname <> ALL (approved);

    IF stray IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: schema public holds relations that are not on the approved list (%s)', stray);
    END IF;

    -- The expected starting state: finvia_test owns every approved table.
    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND c.relname = ANY (approved)
      AND pg_get_userbyid(c.relowner) <> 'finvia_test';

    IF stray IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: approved tables not owned by finvia_test, so the expected starting state does not hold (%s)',
            stray);
    END IF;

    -- Exactly one function, with the exact signature and owner this script expects. The ownership move
    -- in section 3 names it literally; this makes the assumption explicit rather than implicit.
    IF NOT EXISTS (
        SELECT 1 FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
          AND p.oid::regprocedure::text = 'plt_audit_event_append_only()') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: function public.plt_audit_event_append_only() is missing; the append-only audit guarantee depends on it';
    END IF;

    SELECT string_agg(p.oid::regprocedure::text, ', ' ORDER BY p.oid::regprocedure::text) INTO function_names
    FROM pg_proc p
    JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public'
      AND p.oid::regprocedure::text <> 'plt_audit_event_append_only()';

    IF function_names IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: schema public holds functions this script does not know about (%s); review their privileges before separating roles',
            function_names);
    END IF;

    SELECT pg_get_userbyid(p.proowner) INTO function_owner
    FROM pg_proc p
    JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()';

    IF function_owner <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: plt_audit_event_append_only() is owned by %s, expected finvia_test', function_owner);
    END IF;

    -- A SECURITY DEFINER function would run with the definer's rights and escape this model.
    IF EXISTS (
        SELECT 1 FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public' AND p.prosecdef) THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: schema public contains a SECURITY DEFINER function; review its privileges before separating roles';
    END IF;

    -- No sequences: the runtime therefore needs no sequence grant. If a future migration introduces an
    -- identity column, this raises and the grant must be added deliberately, by name.
    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO sequence_names
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'S';

    IF sequence_names IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: schema public holds sequences (%s). The runtime role would need USAGE and SELECT on each one by name; add that grant deliberately before provisioning.',
            sequence_names);
    END IF;
END
$preconditions$;

-- ===================================================================================================
-- 2. Everything from here is one transaction, including the roles themselves.
-- ===================================================================================================
BEGIN;

CREATE ROLE finvia_owner LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;

CREATE ROLE finvia_app LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;

-- No membership either way: the runtime role cannot SET ROLE to the owner, and the owner has no reason
-- to run as the application.
REVOKE finvia_owner FROM finvia_app;
REVOKE finvia_app FROM finvia_owner;

-- ===================================================================================================
-- 3. Ownership, object by object. Sixteen tables, named; one function, by signature.
-- ===================================================================================================
ALTER TABLE public.plt_company OWNER TO finvia_owner;
ALTER TABLE public.plt_company_period OWNER TO finvia_owner;
ALTER TABLE public.plt_audit_event OWNER TO finvia_owner;
ALTER TABLE public.plt_audit_chain OWNER TO finvia_owner;
ALTER TABLE public.plt_audit_checkpoint OWNER TO finvia_owner;
ALTER TABLE public.plt_outbox OWNER TO finvia_owner;
ALTER TABLE public.plt_command_idempotency OWNER TO finvia_owner;
ALTER TABLE public.plt_sequence OWNER TO finvia_owner;
ALTER TABLE public.plt_statutory_parameter OWNER TO finvia_owner;
ALTER TABLE public.plt_statutory_domain_record OWNER TO finvia_owner;
ALTER TABLE public.sec_role OWNER TO finvia_owner;
ALTER TABLE public.sec_role_permission OWNER TO finvia_owner;
ALTER TABLE public.sec_user OWNER TO finvia_owner;
ALTER TABLE public.sec_user_role OWNER TO finvia_owner;
ALTER TABLE public.sec_session OWNER TO finvia_owner;
ALTER TABLE public."__EFMigrationsHistory" OWNER TO finvia_owner;

ALTER FUNCTION public.plt_audit_event_append_only() OWNER TO finvia_owner;

ALTER SCHEMA public OWNER TO finvia_owner;
ALTER DATABASE finvia_test OWNER TO finvia_owner;

-- ===================================================================================================
-- 4. Schema and table privileges for the runtime role.
--
--    SELECT, INSERT, UPDATE   the thirteen tables the application reads, adds to and amends.
--                             UPDATE is how a row is corrected; nothing is ever deleted.
--    SELECT, INSERT           plt_audit_event and plt_audit_checkpoint: append-only. The missing grant
--                             is the same rule as the trigger, enforced one layer earlier.
--    nothing                  __EFMigrationsHistory: the runtime neither reads nor writes it.
-- ===================================================================================================
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO finvia_app;
REVOKE CREATE ON SCHEMA public FROM finvia_app;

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

-- ===================================================================================================
-- 5. The one function, by signature. PUBLIC holds EXECUTE on every new function by default; removing it
--    makes the runtime's ability to fire the append-only trigger a granted right rather than an
--    inherited one.
-- ===================================================================================================
REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plt_audit_event_append_only() TO finvia_app;
GRANT EXECUTE ON FUNCTION public.plt_audit_event_append_only() TO finvia_owner;

-- ===================================================================================================
-- 6. The database itself, and the role that is being retired.
-- ===================================================================================================
REVOKE ALL ON DATABASE finvia_test FROM PUBLIC;
GRANT CONNECT ON DATABASE finvia_test TO finvia_owner;
GRANT CONNECT ON DATABASE finvia_test TO finvia_app;

REVOKE ALL ON SCHEMA public FROM finvia_test;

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
FROM finvia_test;

REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM finvia_test;
REVOKE ALL ON DATABASE finvia_test FROM finvia_test;

-- ===================================================================================================
-- 7. Assertions. Each raises and aborts the transaction; none of this is for a human to eyeball.
-- ===================================================================================================

-- 7.1 The expected objects exist and are owned by the migration role.
DO $assert_objects$
DECLARE
    approved constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
    offender text;
    counted int;
BEGIN
    SELECT count(*) INTO counted
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = ANY (approved);

    IF counted <> array_length(approved, 1) THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'assertion failed: %s of %s approved tables exist', counted, array_length(approved, 1));
    END IF;

    SELECT string_agg(format('%s owned by %s', c.relname, pg_get_userbyid(c.relowner)), ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND (c.relname <> ALL (approved) OR pg_get_userbyid(c.relowner) <> 'finvia_owner');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: unexpected table ownership (%s)', offender);
    END IF;

    -- PostgreSQL moves TOAST tables and their indexes automatically on ALTER TABLE ... OWNER TO;
    -- verify that none of the approved tables' TOAST relations were left behind.
    SELECT string_agg(format('%s.%s owned by %s', tn.nspname, tc.relname, pg_get_userbyid(tc.relowner)), ', ')
    INTO offender
    FROM pg_class p
    JOIN pg_namespace pn ON pn.oid = p.relnamespace
    JOIN pg_class tc ON tc.oid = p.reltoastrelid
    JOIN pg_namespace tn ON tn.oid = tc.relnamespace
    WHERE pn.nspname = 'public'
      AND p.relkind = 'r'
      AND p.relname = ANY (approved)
      AND p.reltoastrelid <> 0
      AND pg_get_userbyid(tc.relowner) <> 'finvia_owner';

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: TOAST table ownership (%s)', offender);
    END IF;

    SELECT string_agg(format('%s.%s owned by %s', in_ns.nspname, ic.relname, pg_get_userbyid(ic.relowner)), ', ')
    INTO offender
    FROM pg_class p
    JOIN pg_namespace pn ON pn.oid = p.relnamespace
    JOIN pg_index ix ON ix.indrelid = p.reltoastrelid
    JOIN pg_class ic ON ic.oid = ix.indexrelid
    JOIN pg_namespace in_ns ON in_ns.oid = ic.relnamespace
    WHERE pn.nspname = 'public'
      AND p.relkind = 'r'
      AND p.relname = ANY (approved)
      AND p.reltoastrelid <> 0
      AND pg_get_userbyid(ic.relowner) <> 'finvia_owner';

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: TOAST index ownership (%s)', offender);
    END IF;

    IF (SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = 'public') <> 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: schema public is not owned by finvia_owner';
    END IF;

    IF (SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = 'finvia_test') <> 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the database is not owned by finvia_owner';
    END IF;

    IF (SELECT pg_get_userbyid(p.proowner)
        FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()')
       <> 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: plt_audit_event_append_only() is not owned by finvia_owner';
    END IF;
END
$assert_objects$;

-- 7.2 Row-level security on exactly the expected tenant tables, each with exactly one permissive
--     FOR ALL policy applying to PUBLIC, whose USING and WITH CHECK both constrain app.company_id.
--     The policy text is read from pg_policies rather than assumed: a policy that lost its WITH CHECK
--     would still scope SELECT correctly while letting every INSERT through, and a count of one would
--     not notice.
DO $assert_rls$
DECLARE
    tenant constant text[] := ARRAY[
        'plt_audit_chain', 'plt_audit_checkpoint', 'plt_audit_event', 'plt_command_idempotency',
        'plt_company', 'plt_company_period', 'plt_outbox', 'plt_sequence',
        'plt_statutory_domain_record', 'plt_statutory_parameter',
        'sec_role', 'sec_role_permission', 'sec_session', 'sec_user_role'
    ];
    offender text;
    guarded text[];
    policy_rows int;
BEGIN
    -- The exact protected set: neither an extra table nor a missing one.
    SELECT array_agg(c.relname ORDER BY c.relname) INTO guarded
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relrowsecurity;

    IF guarded IS DISTINCT FROM (SELECT array_agg(t ORDER BY t) FROM unnest(tenant) AS t) THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'assertion failed: row security enabled on %s, expected exactly %s',
            coalesce(array_to_string(guarded, ', '), 'nothing'),
            array_to_string(tenant, ', '));
    END IF;

    -- Forced on every one of them, and owned by the migration role.
    SELECT string_agg(format('%s (force=%s owner=%s)',
                             c.relname, c.relforcerowsecurity, pg_get_userbyid(c.relowner)), ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND c.relname = ANY (tenant)
      AND (NOT c.relforcerowsecurity OR pg_get_userbyid(c.relowner) <> 'finvia_owner');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: not forced or wrongly owned (%s)', offender);
    END IF;

    -- Exactly one policy per tenant table, and none anywhere else in the schema.
    SELECT count(*) INTO policy_rows FROM pg_policies WHERE schemaname = 'public';

    IF policy_rows <> array_length(tenant, 1) THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'assertion failed: %s policies exist in schema public, expected %s',
            policy_rows, array_length(tenant, 1));
    END IF;

    SELECT array_agg(DISTINCT tablename ORDER BY tablename) INTO guarded
    FROM pg_policies WHERE schemaname = 'public';

    IF guarded IS DISTINCT FROM (SELECT array_agg(t ORDER BY t) FROM unnest(tenant) AS t) THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'assertion failed: policies cover %s, expected exactly %s',
            array_to_string(guarded, ', '), array_to_string(tenant, ', '));
    END IF;

    -- Shape and applicable roles: permissive, FOR ALL, applying to PUBLIC.
    SELECT string_agg(format('%s/%s permissive=%s cmd=%s roles=%s',
                             tablename, policyname, permissive, cmd, roles::text), ', ')
    INTO offender
    FROM pg_policies
    WHERE schemaname = 'public'
      AND (permissive <> 'PERMISSIVE'
           OR cmd <> 'ALL'
           OR NOT ('public' = ANY (roles)));

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: policy shape wrong (%s)', offender);
    END IF;

    -- USING and WITH CHECK must both exist and both constrain the company scope.
    SELECT string_agg(format('%s/%s using=%s check=%s',
                             tablename, policyname, coalesce(qual, '<null>'), coalesce(with_check, '<null>')), ', ')
    INTO offender
    FROM pg_policies
    WHERE schemaname = 'public'
      AND (qual IS NULL
           OR with_check IS NULL
           OR qual NOT LIKE '%current_setting%app.company_id%'
           OR with_check NOT LIKE '%current_setting%app.company_id%');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'assertion failed: policy does not constrain the company scope (%s)', offender);
    END IF;

    -- sec_user is installation-wide by design and must carry no policy at all.
    IF EXISTS (SELECT 1 FROM pg_policies WHERE schemaname = 'public' AND tablename = 'sec_user') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: sec_user carries a row policy; it is installation-wide by design';
    END IF;
END
$assert_rls$;

-- 7.3 Neither role is privileged, neither can become the other, and the old role cannot connect.
DO $assert_roles$
DECLARE
    bad int;
BEGIN
    SELECT count(*) INTO bad
    FROM pg_roles
    WHERE rolname IN ('finvia_owner', 'finvia_app')
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication);
    IF bad > 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a new role holds an elevated attribute';
    END IF;

    SELECT count(*) INTO bad
    FROM pg_auth_members m
    JOIN pg_roles r ON r.oid = m.member
    JOIN pg_roles g ON g.oid = m.roleid
    WHERE r.rolname IN ('finvia_owner', 'finvia_app')
      AND g.rolname IN ('finvia_owner', 'finvia_app');
    IF bad > 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a membership exists between finvia_owner and finvia_app';
    END IF;

    IF has_database_privilege('finvia_test', 'finvia_test', 'CONNECT') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the old finvia_test role can still connect to the dedicated database';
    END IF;

    IF NOT has_database_privilege('finvia_app', 'finvia_test', 'CONNECT') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role cannot connect to the dedicated database';
    END IF;

    IF NOT has_database_privilege('finvia_owner', 'finvia_test', 'CONNECT') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the migration role cannot connect to the dedicated database';
    END IF;

    IF (SELECT d.datacl IS NULL FROM pg_database d WHERE d.datname = 'finvia_test') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: database ACL is still the default, so PUBLIC retains CONNECT/TEMPORARY';
    END IF;

    SELECT count(*) INTO bad
    FROM pg_database d, aclexplode(d.datacl) a
    WHERE d.datname = 'finvia_test'
      AND a.grantee = 0
      AND a.privilege_type IN ('CONNECT', 'TEMPORARY', 'CREATE');
    IF bad > 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: PUBLIC retains a database privilege (CONNECT, TEMPORARY or CREATE)';
    END IF;
END
$assert_roles$;

-- 7.4 The complete effective permission matrix: every table, all seven table privileges, both roles.
--     has_table_privilege reports what the role can actually do, so this covers direct grants, role
--     membership, ownership and PUBLIC — not just the rows in role_table_grants.
DO $assert_matrix$
DECLARE
    amendable constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        'plt_sequence', 'plt_command_idempotency', 'plt_outbox', 'plt_audit_chain'
    ];
    append_only constant text[] := ARRAY['plt_audit_event', 'plt_audit_checkpoint'];
    all_tables constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
    -- MAINTAIN is PostgreSQL 17 and later: VACUUM, ANALYZE, CLUSTER, REFRESH MATERIALIZED VIEW and
    -- REINDEX on the object. The runtime role must not hold it, and the owner necessarily does.
    privileges constant text[] := ARRAY[
        'SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN'
    ];
    expected boolean;
    offender text := '';
    t text;
    p text;
BEGIN
    FOREACH t IN ARRAY all_tables
    LOOP
        FOREACH p IN ARRAY privileges
        LOOP
            expected := (t = ANY (amendable) AND p IN ('SELECT', 'INSERT', 'UPDATE'))
                     OR (t = ANY (append_only) AND p IN ('SELECT', 'INSERT'));

            IF has_table_privilege('finvia_app', format('public.%I', t), p) IS DISTINCT FROM expected THEN
                offender := offender || format('%s/%s expected %s for finvia_app; ', t, p, expected);
            END IF;

            -- The owner must hold every privilege on every table it owns; if it does not, the ownership
            -- move silently failed and the migration role cannot do its job.
            IF NOT has_table_privilege('finvia_owner', format('public.%I', t), p) THEN
                offender := offender || format('%s/%s missing for finvia_owner; ', t, p);
            END IF;
        END LOOP;
    END LOOP;

    IF offender <> '' THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: effective permission matrix: %s', offender);
    END IF;

    -- No table may carry a PUBLIC grant, whatever the matrix above says about the two named roles.
    SELECT string_agg(format('%s:%s', c.relname, a.privilege_type), ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL aclexplode(c.relacl) a
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND a.grantee = 0;

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: PUBLIC holds table privileges (%s)', offender);
    END IF;
END
$assert_matrix$;

-- 7.5 Schema, function and default-privilege guarantees.
DO $assert_privileges$
DECLARE
    public_execute int;
    function_acl_is_null boolean;
BEGIN
    IF has_schema_privilege('finvia_app', 'public', 'CREATE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role can create objects in schema public';
    END IF;

    IF NOT has_schema_privilege('finvia_app', 'public', 'USAGE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role cannot use schema public';
    END IF;

    IF has_database_privilege('finvia_app', 'finvia_test', 'TEMPORARY') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role can create temporary objects';
    END IF;

    IF NOT has_function_privilege('finvia_app', 'public.plt_audit_event_append_only()', 'EXECUTE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role cannot execute the append-only trigger function';
    END IF;

    SELECT p.proacl IS NULL INTO function_acl_is_null
    FROM pg_proc p
    JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()';

    IF function_acl_is_null THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the function ACL is still the default, so PUBLIC may still hold EXECUTE';
    END IF;

    SELECT count(*) INTO public_execute
    FROM pg_proc p
    CROSS JOIN LATERAL aclexplode(p.proacl) a
    WHERE p.oid = 'public.plt_audit_event_append_only()'::regprocedure
      AND a.grantee = 0
      AND a.privilege_type = 'EXECUTE';

    IF public_execute > 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: PUBLIC holds EXECUTE on the append-only trigger function';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_default_acl d JOIN pg_roles r ON r.oid = d.defaclrole
               WHERE r.rolname IN ('finvia_owner', 'finvia_app')) THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: default privileges exist; a future table would inherit grants instead of declaring them';
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'S') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a sequence exists, so the runtime needs a sequence grant that was not applied';
    END IF;
END
$assert_privileges$;

-- 7.6 The privileges that are easy to leave behind by accident: explicit column-level ACLs,
--     effective column privilege drift, database CREATE, membership, and grant options. Each is
--     asserted rather than assumed.
DO $assert_residual$
DECLARE
    amendable constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        'plt_sequence', 'plt_command_idempotency', 'plt_outbox', 'plt_audit_chain'
    ];
    append_only constant text[] := ARRAY['plt_audit_event', 'plt_audit_checkpoint'];
    col_privileges constant text[] := ARRAY['SELECT', 'INSERT', 'UPDATE', 'REFERENCES'];
    table_privileges constant text[] := ARRAY[
        'SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN'
    ];
    offender text := '';
    expected boolean;
    rec record;
    p text;
BEGIN
    IF has_database_privilege('finvia_app', 'finvia_test', 'CREATE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role can create schemas in the database';
    END IF;

    -- Explicit column-level ACLs live on pg_attribute.attacl (information_schema.column_privileges
    -- expands table-level grants to every column and would false-positive here). Any non-null attacl
    -- on a public table means an explicit column grant exists.
    SELECT string_agg(
               format('%s.%s->%s:%s(grantable=%s)',
                      c.relname, a.attname,
                      CASE WHEN acl.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(acl.grantee) END,
                      acl.privilege_type, acl.is_grantable),
               ', ')
    INTO offender
    FROM pg_attribute a
    JOIN pg_class c ON c.oid = a.attrelid
    JOIN pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL aclexplode(a.attacl) acl
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND a.attnum > 0
      AND NOT a.attisdropped
      AND a.attacl IS NOT NULL;

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: explicit column-level ACLs exist (%s)', offender);
    END IF;

    -- Effective column permissions for finvia_app must still match the approved table privilege matrix.
    offender := '';
    FOR rec IN
        SELECT c.relname AS table_name, a.attname AS column_name
        FROM pg_attribute a
        JOIN pg_class c ON c.oid = a.attrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public'
          AND c.relkind = 'r'
          AND a.attnum > 0
          AND NOT a.attisdropped
        ORDER BY c.relname, a.attnum
    LOOP
        FOREACH p IN ARRAY col_privileges
        LOOP
            expected := (rec.table_name = ANY (amendable) AND p IN ('SELECT', 'INSERT', 'UPDATE'))
                     OR (rec.table_name = ANY (append_only) AND p IN ('SELECT', 'INSERT'));

            IF has_column_privilege(
                   'finvia_app',
                   format('public.%I', rec.table_name),
                   rec.column_name,
                   p) IS DISTINCT FROM expected THEN
                offender := offender || format('%s.%s/%s expected %s for finvia_app; ',
                                               rec.table_name, rec.column_name, p, expected);
            END IF;
        END LOOP;
    END LOOP;

    IF offender <> '' THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: effective column privilege matrix: %s', offender);
    END IF;

    -- The runtime role must never hold WITH GRANT OPTION on any table (owner finvia_owner inherently
    -- holds grantable rights on objects it owns, so we check finvia_app directly and check relacl
    -- for any non-owner grant option).
    offender := '';
    FOR rec IN
        SELECT c.relname AS table_name
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r'
        ORDER BY c.relname
    LOOP
        FOREACH p IN ARRAY table_privileges
        LOOP
            IF has_table_privilege('finvia_app', format('public.%I', rec.table_name), p || ' WITH GRANT OPTION') THEN
                offender := offender || format('%s:finvia_app:%s; ', rec.table_name, p);
            END IF;
        END LOOP;
    END LOOP;

    IF offender <> '' THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: runtime grant options exist (%s)', offender);
    END IF;

    SELECT string_agg(
               format('%s:%s->%s:%s',
                      c.relname,
                      pg_get_userbyid(acl.grantor),
                      CASE WHEN acl.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(acl.grantee) END,
                      acl.privilege_type),
               ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL aclexplode(c.relacl) acl
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND acl.is_grantable
      AND acl.grantor <> acl.grantee;

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: delegated grant options exist (%s)', offender);
    END IF;

    -- No membership in either direction: not members of anything, and nothing is a member of them.
    SELECT string_agg(format('%s -> %s (admin=%s)', m.rolname, g.rolname, am.admin_option), ', ')
    INTO offender
    FROM pg_auth_members am
    JOIN pg_roles m ON m.oid = am.member
    JOIN pg_roles g ON g.oid = am.roleid
    WHERE m.rolname IN ('finvia_owner', 'finvia_app') OR g.rolname IN ('finvia_owner', 'finvia_app');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: unexpected role membership (%s)', offender);
    END IF;
END
$assert_residual$;

COMMIT;

-- Step 3 — set the passwords interactively (see the header). Until then neither role can log in.
\echo 'Roles created, ownership moved and grants applied. Now run, in psql:'
\echo '    \password finvia_owner'
\echo '    \password finvia_app'
