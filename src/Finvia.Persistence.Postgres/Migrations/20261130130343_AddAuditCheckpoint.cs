using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class AddAuditCheckpoint : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "plt_audit_checkpoint",
            columns: table => new
            {
                company_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                checkpoint_id = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false),
                checkpoint_seq = table.Column<long>(type: "bigint", nullable: false),
                chain_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                entry_count = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(26)", maxLength: 26, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plt_audit_checkpoint", x => new { x.company_id, x.checkpoint_id });
                table.ForeignKey(
                    name: "FK_plt_audit_checkpoint_plt_company_company_id",
                    column: x => x.company_id,
                    principalTable: "plt_company",
                    principalColumn: "company_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_plt_audit_checkpoint_company_id_checkpoint_seq",
            table: "plt_audit_checkpoint",
            columns: new[] { "company_id", "checkpoint_seq" },
            unique: true);

        migrationBuilder.Sql(
            """
        ALTER TABLE plt_audit_checkpoint ENABLE ROW LEVEL SECURITY;
        ALTER TABLE plt_audit_checkpoint FORCE ROW LEVEL SECURITY;
        CREATE POLICY plt_audit_checkpoint_company_scope ON plt_audit_checkpoint
            USING (company_id = current_setting('app.company_id', true))
            WITH CHECK (company_id = current_setting('app.company_id', true));

        CREATE TRIGGER trg_plt_audit_checkpoint_no_update BEFORE UPDATE ON plt_audit_checkpoint
            FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only();

        CREATE TRIGGER trg_plt_audit_checkpoint_no_delete BEFORE DELETE ON plt_audit_checkpoint
            FOR EACH ROW EXECUTE FUNCTION plt_audit_event_append_only();
        """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "plt_audit_checkpoint");
    }
}
