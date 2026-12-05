-- Scalar JSONB inventory for a pinned PostgreSQL 18 M1 migration profile.
-- Use logical names and deparsed definitions so independent databases can be compared.
WITH relations AS (
    SELECT c.* FROM pg_catalog.pg_class c WHERE c.relnamespace = 'public'::regnamespace
)
SELECT jsonb_build_object(
    'schemas', (SELECT jsonb_agg(nspname ORDER BY nspname COLLATE "C") FROM pg_namespace
                WHERE nspname !~ '^pg_(temp|toast_temp)_'),
    'objects', (
        SELECT jsonb_agg(jsonb_build_array(obj.type, obj.identity)
                ORDER BY obj.type COLLATE "C", obj.identity COLLATE "C")
        FROM pg_depend d
        CROSS JOIN LATERAL pg_identify_object(d.classid, d.objid, d.objsubid) obj
        WHERE d.refclassid = 'pg_namespace'::regclass AND d.refobjid = 'public'::regnamespace
    ),
    'relations', (
        SELECT jsonb_agg(jsonb_build_array(r.relname, r.relkind, r.relpersistence, am.amname,
                ts.spcname, r.reloptions, r.relispartition, r.relreplident, r.relrowsecurity, r.relforcerowsecurity)
                ORDER BY r.relname COLLATE "C")
        FROM relations r LEFT JOIN pg_am am ON am.oid = r.relam
        LEFT JOIN pg_tablespace ts ON ts.oid = r.reltablespace
    ),
    'inheritance', (
        SELECT jsonb_agg(jsonb_build_array(r.relname, n.nspname, parent.relname, i.inhseqno)
                ORDER BY r.relname COLLATE "C", i.inhseqno)
        FROM relations r JOIN pg_inherits i ON i.inhrelid = r.oid
        JOIN pg_class parent ON parent.oid = i.inhparent JOIN pg_namespace n ON n.oid = parent.relnamespace
    ),
    'columns', (
        SELECT jsonb_agg(jsonb_build_array(r.relname, a.attnum, a.attname, format_type(a.atttypid, a.atttypmod),
                a.attnotnull, pg_get_expr(d.adbin, d.adrelid, false), n.nspname, c.collname,
                a.attidentity, a.attgenerated, a.attisdropped, a.attstorage, a.attcompression, a.attoptions)
                ORDER BY r.relname COLLATE "C", a.attnum)
        FROM relations r JOIN pg_attribute a ON a.attrelid = r.oid AND a.attnum > 0
        LEFT JOIN pg_attrdef d ON d.adrelid = r.oid AND d.adnum = a.attnum
        LEFT JOIN pg_collation c ON c.oid = a.attcollation LEFT JOIN pg_namespace n ON n.oid = c.collnamespace
    ),
    'constraints', (
        SELECT jsonb_agg(jsonb_build_array(r.relname, c.conname, c.contype, pg_get_constraintdef(c.oid, false),
                c.condeferrable, c.condeferred, c.conenforced, c.convalidated, c.connoinherit, c.conislocal)
                ORDER BY r.relname COLLATE "C", c.conname COLLATE "C")
        FROM relations r JOIN pg_constraint c ON c.conrelid = r.oid
    ),
    'indexes', (
        SELECT jsonb_agg(jsonb_build_array(t.relname, r.relname, pg_get_indexdef(r.oid, 0, false),
                i.indisprimary, i.indisunique, i.indnullsnotdistinct, i.indisexclusion, i.indimmediate,
                i.indisvalid, i.indisready, i.indislive, i.indisclustered, i.indisreplident)
                ORDER BY r.relname COLLATE "C")
        FROM relations r JOIN pg_index i ON i.indexrelid = r.oid JOIN pg_class t ON t.oid = i.indrelid
    ),
    'policies', (
        SELECT jsonb_agg(jsonb_build_array(r.relname, p.polname, p.polcmd, p.polpermissive,
                pg_get_expr(p.polqual, p.polrelid, false), pg_get_expr(p.polwithcheck, p.polrelid, false),
                (SELECT jsonb_agg(role_name ORDER BY role_name COLLATE "C")
                 FROM (SELECT CASE WHEN role_oid = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(role_oid)::text END AS role_name
                       FROM unnest(p.polroles) AS roles(role_oid)) policy_roles))
                ORDER BY r.relname COLLATE "C", p.polname COLLATE "C")
        FROM relations r JOIN pg_policy p ON p.polrelid = r.oid
    ),
    'functions', (
        SELECT jsonb_agg(pg_get_functiondef(p.oid) ORDER BY p.proname COLLATE "C", pg_get_function_identity_arguments(p.oid))
        FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
    ),
    'triggers', (
        -- Internal FK triggers have OID-dependent names. Compare their constraint, event and enabled state.
        SELECT jsonb_agg(definition ORDER BY definition)
        FROM (
            SELECT jsonb_build_array(r.relname, t.tgtype, t.tgenabled, t.tgfoid::regprocedure::text,
                       t.tgdeferrable, t.tginitdeferred, c.conname, referenced.relname,
                       CASE WHEN NOT t.tgisinternal THEN pg_get_triggerdef(t.oid, false) END) AS definition
            FROM relations r JOIN pg_trigger t ON t.tgrelid = r.oid
            LEFT JOIN pg_constraint c ON c.oid = t.tgconstraint
            LEFT JOIN pg_class referenced ON referenced.oid = c.conrelid
        ) triggers
    ),
    'migrations', (
        SELECT jsonb_agg(jsonb_build_array("MigrationId", "ProductVersion") ORDER BY "MigrationId" COLLATE "C")
        FROM public."__EFMigrationsHistory"
    )
)
