-- Undo scripts/provision-postgres-roles.sql and restore the single-role posture.
--
-- Use this only when the separated roles cannot work and the password is not the problem. It moves
-- ownership back to finvia_test, revokes every privilege the two roles held, drops them, and asserts the
-- result. No row is read, written or deleted.
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 ^
--        -f scripts/revert-postgres-roles.sql
--
-- Structure, matching the forward script:
--   1. PRECONDITIONS, read-only, before anything changes: the expected tables exist, they are owned by
--      finvia_owner (the post-provisioning state), and at least one of the two roles exists.
--   2. ONE TRANSACTION for the whole revert, including DROP ROLE. A failure rolls back every change.
--   3. NO BLANKET STATEMENTS: sixteen tables and one function, named.
--   4. ASSERTIONS, NOT PRINTS: section 5 re-evaluates the effective permission matrix with
--      has_table_privilege, so "the revert worked" is checked rather than reported.
--
-- WHAT THIS RESTORES, AND WHAT IT DOES NOT. This is a restricted single-role recovery, not a byte-exact
-- rollback of the database's ACL state:
--
--   restored   ownership of all sixteen tables, the trigger function, schema public and the database to
--              finvia_test; CONNECT for finvia_test; absence of both separated roles, with every grant
--              they held revoked first so DROP ROLE can succeed; the append-only trigger stays functional
--              because its owner can execute it.
--   NOT        PUBLIC's default CONNECT and TEMPORARY on the database and any PUBLIC privileges on schema
--   restored   public, all of which the forward script removed. The single role does not need them, but
--              any other tool that connected as a different role through PUBLIC would have to be granted
--              explicitly afterwards. The forward script records exactly which of these it removed; the
--              original values are not known to this script and are therefore not invented here.
--   NOT        the passwords of finvia_owner or finvia_app. They are dropped with the roles.
--   untouched  every row, finvia_test's password, pg_hba.conf, and anygrant to a role this script did
--              not create.
--
-- After this runs, the database is the posture the suite was verified in, and FINVIA_POSTGRES_OWNER must
-- be unset before running it again.

\set ON_ERROR_STOP on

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
-- 1. Preconditions. Read-only.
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
    not_owner text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_owner')
       AND NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_app') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: neither finvia_owner nor finvia_app exists, so there is nothing to revert';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: finvia_test does not exist; this is not an installation this script understands';
    END IF;

    SELECT string_agg(name, ', ' ORDER BY name) INTO missing
    FROM unnest(approved) AS name
    WHERE NOT EXISTS (
        SELECT 1
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = name);

    IF missing IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: expected tables are missing from schema public (%s); this is not the installation the forward script produced',
            missing);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
          AND p.oid::regprocedure::text = 'plt_audit_event_append_only()') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: function public.plt_audit_event_append_only() is missing';
    END IF;

    -- The revert expects the post-provisioning state. Anything else means someone has already changed
    -- ownership by hand, and guessing what they intended is how a recovery goes wrong.
    SELECT string_agg(format('%s owned by %s', c.relname, pg_get_userbyid(c.relowner)), ', ' ORDER BY c.relname)
    INTO not_owner
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public'
      AND c.relkind = 'r'
      AND c.relname = ANY (approved)
      AND pg_get_userbyid(c.relowner) <> 'finvia_owner';

    IF not_owner IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: these tables are not owned by finvia_owner, so the state is not the one the forward script produced (%s)',
            not_owner);
    END IF;
END
$preconditions$;

-- ===================================================================================================
-- 2. One transaction for the whole revert.
-- ===================================================================================================
BEGIN;

-- ===================================================================================================
-- 3. Ownership back to the single role, object by object.
-- ===================================================================================================
ALTER TABLE public.plt_company OWNER TO finvia_test;
ALTER TABLE public.plt_company_period OWNER TO finvia_test;
ALTER TABLE public.plt_audit_event OWNER TO finvia_test;
ALTER TABLE public.plt_audit_chain OWNER TO finvia_test;
ALTER TABLE public.plt_audit_checkpoint OWNER TO finvia_test;
ALTER TABLE public.plt_outbox OWNER TO finvia_test;
ALTER TABLE public.plt_command_idempotency OWNER TO finvia_test;
ALTER TABLE public.plt_sequence OWNER TO finvia_test;
ALTER TABLE public.plt_statutory_parameter OWNER TO finvia_test;
ALTER TABLE public.plt_statutory_domain_record OWNER TO finvia_test;
ALTER TABLE public.sec_role OWNER TO finvia_test;
ALTER TABLE public.sec_role_permission OWNER TO finvia_test;
ALTER TABLE public.sec_user OWNER TO finvia_test;
ALTER TABLE public.sec_user_role OWNER TO finvia_test;
ALTER TABLE public.sec_session OWNER TO finvia_test;
ALTER TABLE public."__EFMigrationsHistory" OWNER TO finvia_test;

ALTER FUNCTION public.plt_audit_event_append_only() OWNER TO finvia_test;

ALTER SCHEMA public OWNER TO finvia_test;
ALTER DATABASE finvia_test OWNER TO finvia_test;

-- ===================================================================================================
-- 4. Remove everything the two roles held. Grants survive an ownership change, so each object is named:
--    DROP ROLE would otherwise fail on a remaining privilege.
-- ===================================================================================================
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
FROM finvia_app;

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
FROM finvia_owner;

REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM finvia_app;
REVOKE ALL ON FUNCTION public.plt_audit_event_append_only() FROM finvia_owner;

REVOKE ALL ON SCHEMA public FROM finvia_app;
REVOKE ALL ON SCHEMA public FROM finvia_owner;

REVOKE ALL ON DATABASE finvia_test FROM finvia_app;
REVOKE ALL ON DATABASE finvia_test FROM finvia_owner;

-- The single role needs its database right back; as schema and table owner it needs nothing else.
GRANT CONNECT ON DATABASE finvia_test TO finvia_test;

DROP ROLE IF EXISTS finvia_app;
DROP ROLE IF EXISTS finvia_owner;

-- ===================================================================================================
-- 5. Assertions. Each raises and aborts the transaction.
-- ===================================================================================================
DO $assert_reverted$
DECLARE
    approved constant text[] := ARRAY[
        'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
        'plt_audit_checkpoint', 'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
        'plt_statutory_parameter', 'plt_statutory_domain_record',
        'sec_role', 'sec_role_permission', 'sec_user', 'sec_user_role', 'sec_session',
        '__EFMigrationsHistory'
    ];
    -- Includes MAINTAIN (PostgreSQL 17+): the owner holds every privilege on every table it owns.
    privileges constant text[] := ARRAY[
        'SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN'
    ];
    offender text := '';
    t text;
    p text;
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('finvia_owner', 'finvia_app')) THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a separated role still exists after the revert';
    END IF;

    IF NOT has_database_privilege('finvia_test', 'finvia_test', 'CONNECT') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: finvia_test cannot connect to its own database after the revert';
    END IF;

    FOREACH t IN ARRAY approved
    LOOP
        IF (SELECT pg_get_userbyid(c.relowner)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname = t) <> 'finvia_test' THEN
            offender := offender || format('%s not owned by finvia_test; ', t);
        END IF;

        -- The single role owns every table, so it must hold every privilege on every one of them.
        FOREACH p IN ARRAY privileges
        LOOP
            IF NOT has_table_privilege('finvia_test', format('public.%I', t), p) THEN
                offender := offender || format('%s/%s missing for finvia_test; ', t, p);
            END IF;
        END LOOP;
    END LOOP;

    IF offender <> '' THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: revert incomplete: %s', offender);
    END IF;

    -- Verify associated TOAST tables and TOAST indexes also moved back to finvia_test.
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
      AND pg_get_userbyid(tc.relowner) <> 'finvia_test';

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: TOAST table ownership after revert (%s)', offender);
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
      AND pg_get_userbyid(ic.relowner) <> 'finvia_test';

    IF offender IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: TOAST index ownership after revert (%s)', offender);
    END IF;

    IF (SELECT pg_get_userbyid(p.proowner)
        FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()')
       <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: plt_audit_event_append_only() is not owned by finvia_test after the revert';
    END IF;

    IF NOT has_function_privilege('finvia_test', 'public.plt_audit_event_append_only()', 'EXECUTE') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: finvia_test cannot execute the append-only trigger function after the revert';
    END IF;

    IF (SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = 'public') <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: schema public is not owned by finvia_test after the revert';
    END IF;

    IF (SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = 'finvia_test') <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: the database is not owned by finvia_test after the revert';
    END IF;
END
$assert_reverted$;

COMMIT;

\echo 'Reverted. The database is back to a single role, finvia_test, which owns the schema and can connect.'
\echo 'Unset FINVIA_POSTGRES_OWNER before running the suite again.'
