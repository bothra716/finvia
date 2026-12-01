-- Provision the isolated Finvia test database and its non-superuser role.
--
-- Run once, as an administrator, passing the password as a psql variable so it never lands in a file:
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -v ON_ERROR_STOP=1 -v pw='choose-a-password' \
--        -f scripts/provision-postgres-test.sql
--
-- This script is NOT idempotent by design. If the role or the database already exists it refuses and
-- changes nothing: re-running must never reset an existing password, re-own an existing schema or
-- silently alter a database that already holds data. Provisioning is a one-time, owner-run action.
--
-- The role is deliberately unprivileged: it cannot create roles, databases or extensions, and it
-- cannot bypass row-level security, so a test cannot widen its own reach.

\set ON_ERROR_STOP on

\if :{?pw}
\else
\echo 'ERROR: pass the role password as a psql variable: -v pw=<password>'
\quit 1
\endif

-- Refuse before making any change. Neither a role nor a database of this name may already exist.
DO $guard$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test') THEN
        RAISE EXCEPTION USING
            MESSAGE = 'refusing: role finvia_test already exists; this script never alters an existing role or resets its password';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_database WHERE datname = 'finvia_test') THEN
        RAISE EXCEPTION USING
            MESSAGE = 'refusing: database finvia_test already exists; this script never alters an existing database';
    END IF;
END
$guard$;

-- The role: login only. No superuser, no database creation, no role creation, no replication and no
-- row-level-security bypass. NOINHERIT keeps a future grant from silently widening it.
CREATE ROLE finvia_test LOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS
    PASSWORD :'pw';

-- The database, owned by the role, from a clean template so nothing is inherited from template1.
CREATE DATABASE finvia_test
    OWNER finvia_test
    ENCODING 'UTF8'
    TEMPLATE template0;

-- Inside the new database, hand the public schema to the owner so migrations can create tables, and
-- remove the default PUBLIC create right that every role would otherwise inherit.
\connect finvia_test

ALTER SCHEMA public OWNER TO finvia_test;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT ALL ON SCHEMA public TO finvia_test;

SELECT current_database() AS database,
       current_user AS connected_as,
       (SELECT rolname FROM pg_roles WHERE rolname = 'finvia_test') AS role_created,
       (SELECT rolsuper FROM pg_roles WHERE rolname = 'finvia_test') AS role_is_superuser,
       (SELECT rolbypassrls FROM pg_roles WHERE rolname = 'finvia_test') AS role_bypasses_rls;
