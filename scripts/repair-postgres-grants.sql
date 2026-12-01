-- Idempotent, transactional grant-repair script for an already-separated finvia_test database.
-- Restores the exact per-table privilege matrix for finvia_app without modifying data, roles,
-- ownership, or RLS policies, and verifies all hardened postconditions before COMMIT.
--
-- Usage (owner/admin only, connecting explicitly to -d finvia_test):
--   psql -h 127.0.0.1 -p 5432 -U postgres -d finvia_test -v ON_ERROR_STOP=1 -f scripts/repair-postgres-grants.sql

\set ON_ERROR_STOP on

BEGIN;

-- ===================================================================================================
-- 1. Preconditions (inside BEGIN; any mismatch aborts the transaction cleanly).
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
    wrong_owner text;
    function_owner text;
BEGIN
    IF current_database() <> 'finvia_test' THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: connected to %s, expected finvia_test', current_database());
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_owner')
       OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_app') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: finvia_owner and finvia_app must already exist';
    END IF;

    SELECT string_agg(name, ', ' ORDER BY name) INTO missing
    FROM unnest(approved) AS name
    WHERE NOT EXISTS (
        SELECT 1 FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = name);
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('refusing: missing approved tables (%s)', missing);
    END IF;

    SELECT string_agg(c.relname, ', ' ORDER BY c.relname) INTO stray
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'S') AND c.relname <> ALL (approved);
    IF stray IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('refusing: unexpected relations in schema public (%s)', stray);
    END IF;

    SELECT string_agg(format('%s (%s)', c.relname, pg_get_userbyid(c.relowner)), ', ' ORDER BY c.relname)
    INTO wrong_owner
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname = ANY (approved)
      AND pg_get_userbyid(c.relowner) <> 'finvia_owner';
    IF wrong_owner IS NOT NULL THEN
        RAISE EXCEPTION USING MESSAGE = format('refusing: tables not owned by finvia_owner (%s)', wrong_owner);
    END IF;

    SELECT pg_get_userbyid(p.proowner) INTO function_owner
    FROM pg_proc p
    JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname = 'public' AND p.oid::regprocedure::text = 'plt_audit_event_append_only()';
    IF function_owner IS DISTINCT FROM 'finvia_owner' THEN
        RAISE EXCEPTION USING MESSAGE = format(
            'refusing: plt_audit_event_append_only() owner is %s, expected finvia_owner',
            coalesce(function_owner, '<missing>'));
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
          AND p.oid::regprocedure::text <> 'plt_audit_event_append_only()') THEN
        RAISE EXCEPTION USING MESSAGE = 'refusing: unexpected function(s) found in schema public';
    END IF;
END
$preconditions$;

-- ===================================================================================================
-- 2. Idempotent grant repair for schema, tables, trigger function, and database connect.
-- ===================================================================================================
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

-- ===================================================================================================
-- 3. Hardened postcondition assertions (matching provision-postgres-roles.sql) before COMMIT.
-- ===================================================================================================

-- 3.1 Objects, TOAST relations, schema, database, and function ownership.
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

-- 3.2 Exact RLS, FORCE RLS, and policy inventory.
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

    IF EXISTS (SELECT 1 FROM pg_policies WHERE schemaname = 'public' AND tablename = 'sec_user') THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: sec_user carries a row policy; it is installation-wide by design';
    END IF;
END
$assert_rls$;

-- 3.3 Role attributes, memberships, and database-level privileges.
DO $assert_roles$
DECLARE
    bad int;
BEGIN
    SELECT count(*) INTO bad
    FROM pg_roles
    WHERE rolname IN ('finvia_owner', 'finvia_app')
      AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication);
    IF bad > 0 THEN
        RAISE EXCEPTION USING MESSAGE = 'assertion failed: a role holds an elevated attribute';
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

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'finvia_test')
       AND has_database_privilege('finvia_test', 'finvia_test', 'CONNECT') THEN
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

-- 3.4 Complete effective permission matrix including MAINTAIN and __EFMigrationsHistory denial.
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

            IF NOT has_table_privilege('finvia_owner', format('public.%I', t), p) THEN
                offender := offender || format('%s/%s missing for finvia_owner; ', t, p);
            END IF;
        END LOOP;
    END LOOP;

    IF offender <> '' THEN
        RAISE EXCEPTION USING MESSAGE = format('assertion failed: effective permission matrix: %s', offender);
    END IF;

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

-- 3.5 Schema, function, and default-privilege guarantees.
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

-- 3.6 Residual checks: column ACLs, effective column privileges, grant options, delegated grants, memberships.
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
