-- Undo scripts/provision-postgres-roles.sql and restore the single-role posture.
--
-- Use this only when the separated roles cannot work and the installation must go back to the state it
-- was verified in. It moves ownership back to finvia_test, restores its CONNECT, revokes everything the
-- two new roles held, and drops them. No row is read, written or deleted.
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 ^
--        -f scripts/revert-postgres-roles.sql
--
-- This is one transaction with the same guarantees as the forward script: it either completes or changes
-- nothing. It refuses if the schema is not in the expected post-provisioning state, so it cannot be run
-- against a database it does not understand.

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

DO $guard$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_owner')
       AND NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_app') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: neither finvia_owner nor finvia_app exists, so there is nothing to revert';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: finvia_test does not exist; this is not an installation this script understands';
    END IF;
END
$guard$;

BEGIN;

DO $restore$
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
    -- Ownership back to the single role.
    FOR obj IN
        SELECT c.relname
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public'
          AND c.relkind = 'r'
          AND c.relname = ANY (approved)
          AND pg_get_userbyid(c.relowner) = 'finvia_owner'
    LOOP
        EXECUTE format('ALTER TABLE public.%I OWNER TO finvia_test', obj.relname);
    END LOOP;

    FOR obj IN
        SELECT p.oid::regprocedure AS signature
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
          AND pg_get_userbyid(p.proowner) = 'finvia_owner'
    LOOP
        EXECUTE format('ALTER FUNCTION %s OWNER TO finvia_test', obj.signature);
    END LOOP;

    IF (SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname = 'public') = 'finvia_owner' THEN
        ALTER SCHEMA public OWNER TO finvia_test;
    END IF;

    IF (SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname = 'finvia_test') = 'finvia_owner' THEN
        ALTER DATABASE finvia_test OWNER TO finvia_test;
    END IF;
END
$restore$;

-- Everything the two roles were granted, removed before the roles can be dropped.
DO $revoke$
DECLARE
    role_name text;
BEGIN
    FOREACH role_name IN ARRAY ARRAY['finvia_app', 'finvia_owner']
    LOOP
        CONTINUE WHEN NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = role_name);

        EXECUTE format('REVOKE ALL ON ALL TABLES IN SCHEMA public FROM %I', role_name);
        EXECUTE format('REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM %I', role_name);
        EXECUTE format('REVOKE ALL ON SCHEMA public FROM %I', role_name);
        EXECUTE format('REVOKE ALL ON DATABASE finvia_test FROM %I', role_name);
    END LOOP;
END
$revoke$;

-- The single role needs its schema rights and its CONNECT back.
GRANT ALL ON SCHEMA public TO finvia_test;
GRANT ALL ON ALL TABLES IN SCHEMA public TO finvia_test;
GRANT ALL ON ALL SEQUENCES IN SCHEMA public TO finvia_test;
GRANT CONNECT ON DATABASE finvia_test TO finvia_test;

-- Any function privileges revoked from PUBLIC by the forward script are restored, because the single
-- role needs the append-only trigger to fire.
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
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO PUBLIC', obj.signature);
    END LOOP;
END
$fn$;

DROP ROLE IF EXISTS finvia_app;
DROP ROLE IF EXISTS finvia_owner;

DO $assert$
DECLARE
    remaining int;
BEGIN
    SELECT count(*) INTO remaining FROM pg_roles WHERE rolname IN ('finvia_owner', 'finvia_app');
    IF remaining <> 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a separated role still exists after the revert';
    END IF;

    IF NOT has_database_privilege('finvia_test', 'finvia_test', 'CONNECT') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: finvia_test cannot connect to its own database after the revert';
    END IF;

    SELECT count(*) INTO remaining
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r'
      AND pg_get_userbyid(c.relowner) <> 'finvia_test';
    IF remaining <> 0 THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: %s tables are still not owned by finvia_test', remaining);
    END IF;
END
$assert$;

\echo 'Reverted. The database is back to a single role, finvia_test, which owns the schema and can connect.'
\echo 'Unset FINVIA_POSTGRES_OWNER before running the suite again.'
