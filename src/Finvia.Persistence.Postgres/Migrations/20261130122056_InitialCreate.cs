using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "plt_company",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                company_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                company_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                financial_year_start = table.Column<DateOnly>(type: "date", nullable: false),
                base_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                books_locked_until = table.Column<DateOnly>(type: "date", nullable: true),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_company", x => x.company_id);
            });

        migrationBuilder.CreateTable(
            name: "sec_user",
            columns: table => new
            {
                user_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                password_hash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                failed_attempts = table.Column<int>(type: "integer", nullable: false),
                locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sec_user", x => x.user_id);
            });

        migrationBuilder.CreateTable(
            name: "plt_audit_chain",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                head_seq = table.Column<long>(type: "bigint", nullable: false),
                head_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_audit_chain", x => x.company_id);
                table.ForeignKey(
                    name: "FK_plt_audit_chain_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_audit_event",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                event_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                seq = table.Column<long>(type: "bigint", nullable: false),
                command_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                module = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                entity_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                entity_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                operation = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                field_delta_json = table.Column<string>(type: "text", nullable: false),
                after_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                actor_user_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                prev_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                entry_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                correlation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_audit_event", x => new { x.company_id, x.event_id });
                table.ForeignKey(
                    name: "FK_plt_audit_event_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_command_idempotency",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                command_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                command_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                actor_user_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                result_json = table.Column<string>(type: "text", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_command_idempotency", x => new { x.company_id, x.command_id });
                table.ForeignKey(
                    name: "FK_plt_command_idempotency_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_company_period",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                period_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                period_name = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                period_start = table.Column<DateOnly>(type: "date", nullable: false),
                period_end = table.Column<DateOnly>(type: "date", nullable: false),
                is_locked = table.Column<bool>(type: "boolean", nullable: false),
                locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                locked_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_company_period", x => new { x.company_id, x.period_id });
                table.CheckConstraint("CK_plt_company_period_range", "period_end >= period_start");
                table.ForeignKey(
                    name: "FK_plt_company_period_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_outbox",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                outbox_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                seq = table.Column<long>(type: "bigint", nullable: false),
                command_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                event_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                payload_json = table.Column<string>(type: "text", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_outbox", x => new { x.company_id, x.outbox_id });
                table.ForeignKey(
                    name: "FK_plt_outbox_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_sequence",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                next_value = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_sequence", x => new { x.company_id, x.name });
                table.ForeignKey(
                    name: "FK_plt_sequence_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_statutory_domain_record",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                domain = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                review_record_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                signed_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: true),
                closed_l_items = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_statutory_domain_record", x => new { x.company_id, x.domain });
                table.ForeignKey(
                    name: "FK_plt_statutory_domain_record_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plt_statutory_parameter",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                parameter_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                domain = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                section_ref = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                jurisdiction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                value_rate = table.Column<decimal>(type: "numeric(9,6)", nullable: true),
                value_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: true),
                source_citation = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                citation_text_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                l_item = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reviewer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                review_record_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                fixture_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                fixture_promoted = table.Column<bool>(type: "boolean", nullable: false),
                activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                activated_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_statutory_parameter", x => new { x.company_id, x.parameter_id });
                table.CheckConstraint("CK_plt_statutory_parameter_value", "(value_rate IS NULL) <> (value_amount IS NULL)");
                table.ForeignKey(
                    name: "FK_plt_statutory_parameter_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sec_role",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                role_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                is_system = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sec_role", x => new { x.company_id, x.role_id });
                table.ForeignKey(
                    name: "FK_sec_role_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sec_session",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                session_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                user_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                device_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: true),
                refresh_token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sec_session", x => new { x.company_id, x.session_id });
                table.ForeignKey(
                    name: "FK_sec_session_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_sec_session_sec_user_user_id",
                    column: x => x.user_id,
                    principalTable: "sec_user",
                    principalColumn: "user_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sec_role_permission",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                role_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                permission_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sec_role_permission", x => new { x.company_id, x.role_id, x.permission_code });
                table.ForeignKey(
                    name: "FK_sec_role_permission_sec_role_company_id_role_id",
                    columns: x => new { x.company_id, x.role_id },
                    principalTable: "sec_role",
                    principalColumns: new[] { "company_id", "role_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sec_user_role",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                user_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                role_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sec_user_role", x => new { x.company_id, x.user_id, x.role_id });
                table.ForeignKey(
                    name: "FK_sec_user_role_sec_role_company_id_role_id",
                    columns: x => new { x.company_id, x.role_id },
                    principalTable: "sec_role",
                    principalColumns: new[] { "company_id", "role_id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_sec_user_role_sec_user_user_id",
                    column: x => x.user_id,
                    principalTable: "sec_user",
                    principalColumn: "user_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_plt_audit_event_company_id_seq",
            table: "plt_audit_event",
            columns: new[] { "company_id", "seq" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_plt_command_idempotency_expires_at",
            table: "plt_command_idempotency",
            column: "expires_at");

        migrationBuilder.CreateIndex(
            name: "IX_plt_company_company_code",
            table: "plt_company",
            column: "company_code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_plt_company_period_company_id_period_start",
            table: "plt_company_period",
            columns: new[] { "company_id", "period_start" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_plt_outbox_company_id_processed_at",
            table: "plt_outbox",
            columns: new[] { "company_id", "processed_at" });

        migrationBuilder.CreateIndex(
            name: "IX_plt_outbox_company_id_seq",
            table: "plt_outbox",
            columns: new[] { "company_id", "seq" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_plt_statutory_parameter_company_id_domain_code_effective_fr~",
            table: "plt_statutory_parameter",
            columns: new[] { "company_id", "domain", "code", "effective_from" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sec_role_company_id_name",
            table: "sec_role",
            columns: new[] { "company_id", "name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sec_session_company_id_user_id",
            table: "sec_session",
            columns: new[] { "company_id", "user_id" });

        migrationBuilder.CreateIndex(
            name: "IX_sec_session_user_id",
            table: "sec_session",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_sec_user_username",
            table: "sec_user",
            column: "username",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sec_user_role_company_id_role_id",
            table: "sec_user_role",
            columns: new[] { "company_id", "role_id" });

        migrationBuilder.CreateIndex(
            name: "IX_sec_user_role_user_id",
            table: "sec_user_role",
            column: "user_id");

        // Row-level security is mandatory on every PostgreSQL deployment (08 §2.2). FORCE means the
        // owner is not exempt, and current_setting(..., true) returns NULL when no scope is set, so a
        // missing scope is a denial rather than a wildcard.
        migrationBuilder.Sql(
            """
            DO $$
            DECLARE
                tenant_table text;
            BEGIN
                FOREACH tenant_table IN ARRAY ARRAY[
                    'plt_company', 'plt_company_period', 'plt_audit_event', 'plt_audit_chain',
                    'plt_outbox', 'plt_command_idempotency', 'plt_sequence',
                    'plt_statutory_parameter', 'plt_statutory_domain_record',
                    'sec_role', 'sec_role_permission', 'sec_user_role', 'sec_session']
                LOOP
                    EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', tenant_table);
                    EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', tenant_table);
                    EXECUTE format(
                        'CREATE POLICY %I ON %I USING (company_id = current_setting(''app.company_id'', true)) WITH CHECK (company_id = current_setting(''app.company_id'', true))',
                        tenant_table || '_company_scope', tenant_table);
                END LOOP;
            END
            $$;
            """);

        // The audit trail is append-only in the database, not only in the model (06 §5.3).
        migrationBuilder.Sql(
            """
            CREATE FUNCTION plt_audit_event_append_only() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'AUDIT_APPEND_ONLY';
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_plt_audit_event_no_update BEFORE UPDATE ON plt_audit_event
                FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only();

            CREATE TRIGGER trg_plt_audit_event_no_delete BEFORE DELETE ON plt_audit_event
                FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "plt_audit_chain");

        migrationBuilder.DropTable(
            name: "plt_audit_event");

        migrationBuilder.DropTable(
            name: "plt_command_idempotency");

        migrationBuilder.DropTable(
            name: "plt_company_period");

        migrationBuilder.DropTable(
            name: "plt_outbox");

        migrationBuilder.DropTable(
            name: "plt_sequence");

        migrationBuilder.DropTable(
            name: "plt_statutory_domain_record");

        migrationBuilder.DropTable(
            name: "plt_statutory_parameter");

        migrationBuilder.DropTable(
            name: "sec_role_permission");

        migrationBuilder.DropTable(
            name: "sec_session");

        migrationBuilder.DropTable(
            name: "sec_user_role");

        migrationBuilder.DropTable(
            name: "sec_role");

        migrationBuilder.DropTable(
            name: "sec_user");

        migrationBuilder.DropTable(
            name: "plt_company");

        migrationBuilder.Sql("DROP FUNCTION IF EXISTS plt_audit_event_append_only();");
    }
}
