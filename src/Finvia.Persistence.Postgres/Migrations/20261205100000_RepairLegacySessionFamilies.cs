using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Finvia.Persistence.Postgres.Migrations;

/// <summary>Retires refresh tokens affected by the original owner-scoped session-family backfill.</summary>
[DbContext(typeof(FinviaDbContext))]
[Migration("20261205100000_RepairLegacySessionFamilies")]
public sealed class RepairLegacySessionFamilies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Forced RLS otherwise hides the affected rows from the migration owner.
        // Keep the exception to FORCE under the exclusive table lock in this single statement.
        migrationBuilder.Sql(
            """
            DO $repair_session_families$
            BEGIN
                LOCK TABLE public.sec_session IN ACCESS EXCLUSIVE MODE;
                IF NOT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_class
                    WHERE oid = 'public.sec_session'::pg_catalog.regclass AND relkind = 'r'
                        AND relowner = (current_user::pg_catalog.regrole)::oid
                        AND relrowsecurity AND relforcerowsecurity
                ) THEN
                    RAISE EXCEPTION 'Session repair requires the table owner and enabled, forced RLS';
                END IF;

                ALTER TABLE public.sec_session NO FORCE ROW LEVEL SECURITY;

                -- Reject malformed existing session IDs regardless of family_id.
                IF EXISTS (
                    SELECT 1 FROM public.sec_session
                    WHERE session_id !~ '^[0-7][0-9A-HJKMNP-TV-Z]{25}$'
                ) THEN
                    RAISE EXCEPTION 'Session repair found malformed existing session IDs';
                END IF;

                -- Reject malformed existing nonblank family IDs rather than silently leaving them unchanged.
                IF EXISTS (
                    SELECT 1 FROM public.sec_session
                    WHERE family_id <> '' AND family_id !~ '^[0-7][0-9A-HJKMNP-TV-Z]{25}$'
                ) THEN
                    RAISE EXCEPTION 'Session repair found malformed existing family IDs';
                END IF;

                IF EXISTS (
                    SELECT 1 FROM public.sec_session AS b
                    WHERE b.family_id = '' AND EXISTS (
                        SELECT 1 FROM public.sec_session AS f
                        WHERE f.company_id = b.company_id AND f.family_id = b.session_id
                    )
                ) THEN
                    RAISE EXCEPTION 'Session repair cannot assign an unambiguous retired family ID';
                END IF;

                -- Legacy lineage is unavailable. Revoke every still-unrevoked refresh token
                -- for the affected company/user, retaining existing family links and revocation times.
                WITH affected AS MATERIALIZED (
                    SELECT DISTINCT company_id, user_id
                    FROM public.sec_session WHERE family_id = ''
                )
                UPDATE public.sec_session AS s
                SET family_id = CASE WHEN s.family_id = '' THEN s.session_id ELSE s.family_id END,
                    revoked_at = COALESCE(s.revoked_at, transaction_timestamp())
                FROM affected AS a
                WHERE s.company_id = a.company_id AND s.user_id = a.user_id
                    AND (s.family_id = '' OR s.revoked_at IS NULL);

                ALTER TABLE public.sec_session FORCE ROW LEVEL SECURITY;
            END;
            $repair_session_families$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // This data-only repair must never re-enable retired refresh tokens.
    }
}
