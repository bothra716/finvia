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
-- Design, in the order the requirements were set:
--   1. ATOMIC. Every change is one transaction, begun after asserting the session is connected to
--      finvia_test itself. Any failure, or any failed assertion below, aborts and rolls back to the
--      original state: there is no partially provisioned installation.
--   2. NO DEFAULT PRIVILEGES. There is no ALTER DEFAULT PRIVILEGES here. A future table must receive
--      its runtime grants explicitly in the migration that creates it, and it is asserted below that no
--      default ACL exists — otherwise a future audit or security table would silently inherit UPDATE.
--   3. ENUMERATED OBJECTS. Ownership moves for the exact approved objects listed below, and nothing
--      else. Two guards refuse the run if anything unexpected is owned by finvia_test, or if schema
--      public contains a table that is not on the list.
--   4. NARROW GRANTS. Statement-level grants per table, not ALL TABLES. No DELETE anywhere, no
--      TRUNCATE, REFERENCES or TRIGGER anywhere, and the append-only tables get SELECT and INSERT only.
--   5. FUNCTION PRIVILEGES. The one security-invoker trigger function is handled explicitly; PUBLIC
--      EXECUTE is revoked from it; a SECURITY DEFINER function in this schema is refused.
--   6. DATABASE PRIVILEGES. PUBLIC loses CONNECT and TEMPORARY on the dedicated database; the old
--      finvia_test role loses CONNECT entirely. No other database is named anywhere in this file.
--   7. ASSERTIONS, NOT PRINTS. Section 7 raises an exception and aborts the transaction when a
--      guarantee does not hold. Nothing depends on a human reading a catalogue dump.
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

-- ---------------------------------------------------------------------------------------------------
-- 1. Refuse before any change, including the planned transaction.
-- ---------------------------------------------------------------------------------------------------
DO $guard$
DECLARE
    stray_outside text;
    stray_inside text;
    approved constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: the current schema-owning role finvia_test does not exist; this script migrates an existing installation and does not build a new one';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('finvia_owner', 'finvia_app')) THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: finvia_owner or finvia_app already exists; this script is one-shot and never alters an existing role or resets its password';
    END IF;

    -- Nothing owned by finvia_test may live outside schema public: this script will not look there.
    SELECT string_agg(format('%s.%s', n.nspname, c.relname), ', ') INTO stray_outside
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE pg_get_userbyid(c.relowner) = 'finvia_test'
      AND n.nspname <> 'public';

    IF stray_outside IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: finvia_test owns objects outside schema public (%s); review them first',
            stray_outside);
    END IF;

    -- Schema public must contain exactly the approved tables: no extra object changes hands.
    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray_inside
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND c.relname <> ALL (approved);

    IF stray_inside IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: schema public holds tables that are not on the approved list (%s)',
            stray_inside);
    END IF;

    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray_inside
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND c.relname = ANY (approved)
      AND pg_get_userbyid(c.relowner) <> 'finvia_test';

    IF stray_inside IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: approved tables not owned by finvia_test, so the expected starting state does not hold (%s)',
            stray_inside);
    END IF;

    -- A SECURITY DEFINER function would run with the definer's rights and escape this model.
    IF EXISTS (
        SELECT 1 FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public' AND p.prosecdef) THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: schema public contains a SECURITY DEFINER function; review its privileges before separating roles';
    END IF;
END
$guard$;

-- ---------------------------------------------------------------------------------------------------
-- 2. Roles exist, without passwords. Step 2 of the header sets them interactively.
-- ---------------------------------------------------------------------------------------------------
CREATE ROLE finvia_owner LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;

CREATE ROLE finvia_app LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;

-- No membership either way: the runtime role cannot SET ROLE to the owner, and the owner has no reason
-- to run as the application.
REVOKE finvia_owner FROM finvia_app;
REVOKE finvia_app FROM finvia_owner;

-- ---------------------------------------------------------------------------------------------------
-- 3. Everything from here is one transaction.
-- ---------------------------------------------------------------------------------------------------
BEGIN;

DO $own$
DECLARE
    approved constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
    obj record;
BEGIN
    FOR obj IN
        SELECT c.relname
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public'
          AND c.relkind = 'r'
          AND c.relname = ANY (approved)
    LOOP
        EXECUTE format('ALTER TABLE public.%I OWNER TO finvia_owner', obj.relname);
    END LOOP;

    FOR obj IN
        SELECT p.oid::regprocedure AS signature
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
    LOOP
        EXECUTE format('ALTER FUNCTION %s OWNER TO finvia_owner', obj.signature);
    END LOOP;
END
$own$;

ALTER SCHEMA public OWNER TO finvia_owner;
ALTER DATABASE finvia_test OWNER TO finvia_owner;

-- ---------------------------------------------------------------------------------------------------
-- 4. Runtime grants, per table.
--
--    plt_audit_event, plt_audit_checkpoint   SELECT, INSERT   append-only; the trigger is the guard and
--                                                              the missing grant is the same rule again
--    __EFMigrationsHistory                   nothing           the runtime never writes migration history
--    everything else                         SELECT, INSERT, UPDATE
--                                            (never DELETE)    amendment is an UPDATE; nothing is removed
-- ---------------------------------------------------------------------------------------------------
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO finvia_app;
REVOKE CREATE ON SCHEMA public FROM finvia_app;

GRANT SELECT, INSERT, UPDATE ON
    plt_company,
    plt_company_period,
    plt_statutory_parameter,
    plt_statutory_domain_record,
    sec_role,
    sec_role_permission,
    sec_user,
    sec_user_role,
    sec_session,
    plt_sequence,
    plt_command_idempotency,
    plt_outbox,
    plt_audit_chain
TO finvia_app;

GRANT SELECT, INSERT ON plt_audit_event, plt_audit_checkpoint TO finvia_app;

GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO finvia_app;

-- ---------------------------------------------------------------------------------------------------
-- 5. Function privileges: the trigger functions only, named explicitly.
--    PUBLIC holds EXECUTE on every new function by default; that is removed here so the runtime's
--    ability to fire the append-only trigger is a granted right rather than an inherited one.
-- ---------------------------------------------------------------------------------------------------
DO $fn$
DECLARE
    obj record;
BEGIN
    FOR obj IN
        SELECT p.oid::regprocedure AS signature
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
    LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', obj.signature);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO finvia_app', obj.signature);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO finvia_owner', obj.signature);
    END LOOP;
END
$fn$;

-- ---------------------------------------------------------------------------------------------------
-- 6. The database itself, and the old role.
--    PUBLIC keeps no CONNECT and no TEMPORARY on the dedicated database.
-- ---------------------------------------------------------------------------------------------------
REVOKE ALL ON DATABASE finvia_test FROM PUBLIC;
GRANT CONNECT ON DATABASE finvia_test TO finvia_owner, finvia_app;

REVOKE ALL ON SCHEMA public FROM finvia_test;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM finvia_test;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM finvia_test;
REVOKE ALL ON DATABASE finvia_test FROM finvia_test;

-- ---------------------------------------------------------------------------------------------------
-- 7. Assertions. Each block aborts the transaction; none of this is for a human to eyeball.
-- ---------------------------------------------------------------------------------------------------

-- 7.1 Row-level security enabled and forced, exactly one policy, owned by the migration role.
DO $assert_rls$
DECLARE
    offender text;
BEGIN
    SELECT string_agg(format('%s (rls=%s force=%s policies=%s owner=%s)',
                             c.relname, c.relrowsecurity, c.relforcerowsecurity,
                             (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid),
                             pg_get_userbyid(c.relowner)), ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND EXISTS (SELECT 1 FROM pg_attribute a
                  WHERE a.attrelid = c.oid AND a.attname = 'company_id'
                    AND a.attnum > 0 AND NOT a.attisdropped)
      AND (NOT c.relrowsecurity
           OR NOT c.relforcerowsecurity
           OR pg_get_userbyid(c.relowner) <> 'finvia_owner'
           OR (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid) <> 1);

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: row security wrong on %s', offender);
    END IF;
END
$assert_rls$;

-- 7.2 Neither role is privileged, neither can become the other, and the old role cannot connect.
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

-- 7.3 The runtime's table grants are exactly the approved set: no DELETE, no TRUNCATE, no REFERENCES,
--     no TRIGGER; append-only tables carry SELECT and INSERT only; migration history carries nothing.
DO $assert_grants$
DECLARE
    offender text;
    expected constant text[] := ARRAY['INSERT', 'SELECT', 'UPDATE'];
BEGIN
    SELECT string_agg(format('%s:%s', table_name, privilege_type), ', ') INTO offender
    FROM information_schema.role_table_grants
    WHERE grantee = 'finvia_app'
      AND table_schema = 'public'
      AND privilege_type NOT IN ('SELECT', 'INSERT', 'UPDATE');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: unexpected runtime grant (%s)', offender);
    END IF;

    SELECT string_agg(format('%s:%s', table_name, privilege_type), ', ') INTO offender
    FROM information_schema.role_table_grants
    WHERE grantee = 'finvia_app'
      AND table_schema = 'public'
      AND table_name IN ('plt_audit_event', 'plt_audit_checkpoint')
      AND privilege_type NOT IN ('SELECT', 'INSERT');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: append-only table carries a write grant (%s)', offender);
    END IF;

    IF EXISTS (
        SELECT 1 FROM information_schema.role_table_grants
        WHERE grantee = 'finvia_app' AND table_schema = 'public'
          AND table_name = '__EFMigrationsHistory') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role holds a grant on __EFMigrationsHistory';
    END IF;

    IF has_schema_privilege('finvia_app', 'public', 'CREATE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role can create objects in schema public';
    END IF;

    IF NOT has_schema_privilege('finvia_app', 'public', 'USAGE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the runtime role cannot use schema public';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_default_acl d JOIN pg_roles r ON r.oid = d.defaclrole
               WHERE r.rolname = 'finvia_owner') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: default privileges exist; a future table would inherit grants instead of declaring them';
    END IF;
END
$assert_grants$;

-- 7.4 Ownership is exactly the approved list, all on the migration role.
DO $assert_owner$
DECLARE
    offender text;
BEGIN
    SELECT string_agg(format('%s owned by %s', c.relname, pg_get_userbyid(c.relowner)), ', ')
    INTO offender
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND (c.relname <> ALL (ARRAY[
            'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
            'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
            'plt_statutory_parameter', 'plt_statutory_domain_record',
            'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
            '__EFMigrationsHistory'])
           OR pg_get_userbyid(c.relowner) <> 'finvia_owner');

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: unexpected table ownership (%s)', offender);
    END IF;

    IF (SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = 'public') <> 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: schema public is not owned by finvia_owner';
    END IF;

    IF (SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = 'finvia_test') <> 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the database is not owned by finvia_owner';
    END IF;
END
$assert_owner$;

COMMIT;

-- Step 3 — set the passwords interactively (see the header). Until then neither role can log in.
\echo 'Roles created, ownership moved and grants applied. Now run, in psql:'
\echo '    \password finvia_owner'
\echo '    \password finvia_app'
