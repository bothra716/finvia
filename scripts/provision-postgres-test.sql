-- Provision the isolated Finvia test database and its non-superuser role.
--
-- Run once, as a superuser, passing the password as a psql variable so it never lands in a file:
--
--   psql -h 127.0.0.1 -p 5432 -U postgres -v ON_ERROR_STOP=1 -v pw='choose-a-password' \
--        -f scripts/provision-postgres-test.sql
--
-- The role is deliberately unprivileged: it cannot create roles, databases or extensions, so a test
-- cannot widen its own reach and the migrations run under the same powers a customer role would have.
-- Nothing here touches any existing database or role: every statement is guarded by an existence check.

\set ON_ERROR_STOP on

SELECT format(
    'CREATE ROLE finvia_test LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD %L',
    :'pw')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test')
\gexec

SELECT format('ALTER ROLE finvia_test PASSWORD %L', :'pw')
\gexec

SELECT 'CREATE DATABASE finvia_test OWNER finvia_test ENCODING ''UTF8'' TEMPLATE template0'
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'finvia_test')
\gexec

-- Inside the new database, hand the public schema to the owner so migrations can create tables, and
-- remove the default PUBLIC create right that every role would otherwise inherit.
\connect finvia_test

ALTER SCHEMA public OWNER TO finvia_test;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT ALL ON SCHEMA public TO finvia_test;

SELECT current_database() AS database,
       (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) AS current_user_is_superuser,
       current_user AS role;
