-- Run by the isolated launcher as postgres after its same-session system identifier guard.
-- The runtime role has no CONNECT on this database until the marker and grant commit together.
BEGIN ISOLATION LEVEL REPEATABLE READ;
SET LOCAL search_path = pg_catalog, public;
SET LOCAL row_security = off;

DO $verify$
DECLARE
    writable text[] := ARRAY[
        'plt_audit_chain', 'plt_command_idempotency', 'plt_company', 'plt_company_period',
        'plt_outbox', 'plt_sequence', 'plt_statutory_domain_record', 'plt_statutory_parameter',
        'sec_role', 'sec_role_permission', 'sec_session', 'sec_user', 'sec_user_role'];
    append_only text[] := ARRAY['plt_audit_checkpoint', 'plt_audit_event'];
    application_tables text[] := writable || append_only;
    expected_tables text[] := application_tables || '__EFMigrationsHistory'::text;
    owner_oid oid := 'finvia_owner'::regrole;
    runtime_oid oid := 'finvia_app'::regrole;
    guard_expression text := '((company_id)::text = current_setting(''app.company_id''::text, true))';
    relation record;
    operation text;
    allowed boolean;
    has_rows boolean;
    failed_check text;
BEGIN
    failed_check := CASE
        WHEN current_database() !~ '^finvia_m1_kernel_[0-9a-f]{32}$'
            THEN 'database_name'
        WHEN (SELECT datdba FROM pg_database WHERE datname = current_database()) IS DISTINCT FROM owner_oid
            THEN 'database_owner'
        WHEN (SELECT nspowner FROM pg_namespace WHERE nspname = 'public') IS DISTINCT FROM owner_oid
            THEN 'public_schema_owner'
        WHEN EXISTS (SELECT 1 FROM pg_namespace WHERE nspname NOT IN ('public', 'information_schema')
                     AND NOT starts_with(nspname, 'pg_'))
            THEN 'namespace_inventory'
        WHEN EXISTS (SELECT 1 FROM pg_roles WHERE oid IN (owner_oid, runtime_oid)
                     AND (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication OR rolinherit OR NOT rolcanlogin))
            THEN 'role_attributes'
        WHEN EXISTS (SELECT 1 FROM pg_auth_members WHERE member IN (owner_oid, runtime_oid) OR roleid IN (owner_oid, runtime_oid))
            THEN 'role_membership'
        WHEN EXISTS (SELECT 1 FROM pg_database d, LATERAL aclexplode(coalesce(d.datacl, acldefault('d', d.datdba))) a
                     WHERE d.datname = current_database() AND a.grantee <> owner_oid)
            THEN 'database_acl'
        WHEN has_database_privilege(runtime_oid, current_database(), 'CONNECT')
            THEN 'runtime_database_connect'
        WHEN has_database_privilege(runtime_oid, current_database(), 'CREATE')
            THEN 'runtime_database_create'
        WHEN has_database_privilege(runtime_oid, current_database(), 'TEMPORARY')
            THEN 'runtime_database_temporary'
        WHEN has_function_privilege(runtime_oid, 'pg_catalog.pg_control_system()', 'EXECUTE')
            THEN 'runtime_control_system_execute'
        WHEN NOT has_schema_privilege(runtime_oid, 'public', 'USAGE')
            THEN 'runtime_public_schema_usage'
        WHEN has_schema_privilege(runtime_oid, 'public', 'CREATE')
            THEN 'runtime_public_schema_create'
        WHEN has_schema_privilege(runtime_oid, 'public', 'USAGE WITH GRANT OPTION,CREATE WITH GRANT OPTION')
            THEN 'runtime_public_schema_grant_option'
        WHEN EXISTS (SELECT 1 FROM pg_namespace s, LATERAL aclexplode(s.nspacl) a
                     WHERE s.nspname = 'public' AND a.grantee <> owner_oid
                     AND NOT (a.grantee = runtime_oid AND a.privilege_type = 'USAGE' AND NOT a.is_grantable))
            THEN 'public_schema_acl'
    END;
    IF failed_check IS NOT NULL THEN
        RAISE EXCEPTION 'M1 kernel admission precondition failed [%]', failed_check;
    END IF;

    IF (SELECT array_agg(c.relname::text ORDER BY c.relname COLLATE "C")
        FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r')
        IS DISTINCT FROM (SELECT array_agg(t ORDER BY t COLLATE "C") FROM unnest(expected_tables) AS u(t))
        OR EXISTS (SELECT 1 FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace
                   AND (c.relowner <> owner_oid OR c.relkind NOT IN ('r', 'i')))
        OR (SELECT array_agg(h."MigrationId"::text ORDER BY h."MigrationId") FROM public."__EFMigrationsHistory" h)
            IS DISTINCT FROM ARRAY[
                '20261130122056_InitialCreate', '20261130130343_AddAuditCheckpoint',
                '20261130134050_AddStatutoryParameterRangeChecks', '20261201131502_AddSessionFamilyId',
                '20261201134444_AddCommandIdempotencyRequestHash', '20261205100000_RepairLegacySessionFamilies']
    THEN
        RAISE EXCEPTION 'Unexpected M1 kernel relation inventory, ownership or migration history';
    END IF;

    IF /* M1_KERNEL_SCHEMA_MISMATCH */ TRUE THEN
        RAISE EXCEPTION 'M1 kernel schema differs from the migration-derived reference';
    END IF;

    IF (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace) <> 1
        OR NOT EXISTS (
            SELECT 1 FROM pg_proc p
            WHERE p.oid = 'public.plt_audit_event_append_only()'::regprocedure AND p.proowner = owner_oid
              AND p.prorettype = 'trigger'::regtype AND NOT p.prosecdef
              AND has_function_privilege(runtime_oid, p.oid, 'EXECUTE')
              AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                              WHERE a.grantee <> owner_oid AND NOT
                              (a.grantee = runtime_oid AND a.privilege_type = 'EXECUTE' AND NOT a.is_grantable)))
        OR (SELECT count(*) FROM pg_trigger t JOIN pg_class c ON t.tgrelid = c.oid
            WHERE c.relnamespace = 'public'::regnamespace AND NOT t.tgisinternal) <> 4
    THEN
        RAISE EXCEPTION 'Unexpected M1 kernel audit function or trigger inventory';
    END IF;

    FOR relation IN SELECT c.oid, c.relname::text AS name, c.relacl, c.relrowsecurity, c.relforcerowsecurity
        FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
    LOOP
        FOREACH operation IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN']
        LOOP
            allowed := (relation.name = ANY(application_tables) AND operation IN ('SELECT', 'INSERT'))
                OR (relation.name = ANY(writable) AND operation = 'UPDATE');
            IF has_table_privilege(runtime_oid, relation.oid, operation) <> allowed
                OR has_table_privilege(runtime_oid, relation.oid, operation || ' WITH GRANT OPTION')
            THEN
                RAISE EXCEPTION 'Unexpected M1 kernel runtime privilege on %', relation.name;
            END IF;
        END LOOP;
        IF EXISTS (SELECT 1 FROM aclexplode(relation.relacl) a WHERE a.grantee NOT IN (owner_oid, runtime_oid))
            OR EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = relation.oid AND a.attacl IS NOT NULL)
        THEN
            RAISE EXCEPTION 'Unexpected M1 kernel grants on %', relation.name;
        END IF;

        IF relation.name = ANY(application_tables) AND relation.name <> 'sec_user' THEN
            IF NOT (relation.relrowsecurity AND relation.relforcerowsecurity)
                OR (SELECT count(*) FROM pg_policy WHERE polrelid = relation.oid) <> 1
                OR NOT EXISTS (
                    SELECT 1 FROM pg_policy p WHERE p.polrelid = relation.oid
                      AND p.polname = relation.name || '_company_scope'
                      AND p.polcmd = '*' AND p.polpermissive AND p.polroles = ARRAY[0::oid]
                      AND pg_get_expr(p.polqual, p.polrelid) = guard_expression
                      AND pg_get_expr(p.polwithcheck, p.polrelid) = guard_expression)
            THEN
                RAISE EXCEPTION 'Unexpected M1 kernel company policy on %', relation.name;
            END IF;
        ELSIF relation.relrowsecurity OR relation.relforcerowsecurity
            OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = relation.oid)
        THEN
            RAISE EXCEPTION 'Unexpected M1 kernel policy on non-tenant table %', relation.name;
        END IF;

        IF relation.name = ANY(append_only) AND (
            SELECT count(*) FROM pg_trigger t WHERE t.tgrelid = relation.oid AND NOT t.tgisinternal
              AND t.tgenabled = 'O' AND t.tgfoid = 'public.plt_audit_event_append_only()'::regprocedure
              AND ((t.tgtype = 19 AND t.tgname = 'trg_' || relation.name || '_no_update')
                OR (t.tgtype = 11 AND t.tgname = 'trg_' || relation.name || '_no_delete'))) <> 2
        THEN
            RAISE EXCEPTION 'Missing M1 kernel append-only guards on %', relation.name;
        END IF;

        IF relation.name = ANY(application_tables) THEN
            EXECUTE format('SELECT EXISTS (SELECT 1 FROM public.%I)', relation.name) INTO has_rows;
            IF has_rows THEN
                RAISE EXCEPTION 'M1 kernel admission refuses existing application data in %', relation.name;
            END IF;
        END IF;
    END LOOP;
END
$verify$;

CREATE SCHEMA finvia_m1_kernel_guard AUTHORIZATION postgres;
REVOKE ALL ON SCHEMA finvia_m1_kernel_guard FROM PUBLIC;
CREATE TABLE finvia_m1_kernel_guard.provisioning (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    profile text NOT NULL,
    system_identifier text NOT NULL,
    database_oid oid NOT NULL,
    database_name name NOT NULL,
    run_id uuid NOT NULL,
    server_started_at timestamptz NOT NULL
);
REVOKE ALL ON TABLE finvia_m1_kernel_guard.provisioning FROM PUBLIC;
GRANT USAGE ON SCHEMA finvia_m1_kernel_guard TO finvia_app;
GRANT SELECT ON TABLE finvia_m1_kernel_guard.provisioning TO finvia_app;
INSERT INTO finvia_m1_kernel_guard.provisioning
    (profile, system_identifier, database_oid, database_name, run_id, server_started_at)
SELECT 'm1-kernel-v1', ctl.system_identifier::text, d.oid, d.datname,
    substring(d.datname::text from length('finvia_m1_kernel_') + 1)::uuid, pg_postmaster_start_time()
FROM pg_database d CROSS JOIN pg_catalog.pg_control_system() ctl
WHERE d.datname = current_database()
RETURNING database_oid::text;
SELECT format('GRANT CONNECT ON DATABASE %I TO finvia_app', current_database()) \gexec
COMMIT;
