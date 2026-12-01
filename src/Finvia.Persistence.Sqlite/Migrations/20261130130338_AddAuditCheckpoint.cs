using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Sqlite.Migrations;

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
                company_id = table.Column<string>(type: "TEXT", maxLength: 26, nullable: false),
                checkpoint_id = table.Column<string>(type: "TEXT", maxLength: 26, nullable: false),
                checkpoint_seq = table.Column<long>(type: "INTEGER", nullable: false),
                chain_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                entry_count = table.Column<long>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                created_by = table.Column<string>(type: "TEXT", maxLength: 26, nullable: false)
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

        // The checkpoint is the witness that catches entries deleted from the end of the chain, so it is
        // append-only itself and cannot be written across a company boundary (06 §5.5).
        migrationBuilder.Sql(
            "CREATE TRIGGER trg_plt_audit_checkpoint_no_update BEFORE UPDATE ON plt_audit_checkpoint " +
            "BEGIN SELECT RAISE(ABORT, 'AUDIT_APPEND_ONLY'); END;");
        migrationBuilder.Sql(
            "CREATE TRIGGER trg_plt_audit_checkpoint_no_delete BEFORE DELETE ON plt_audit_checkpoint " +
            "BEGIN SELECT RAISE(ABORT, 'AUDIT_APPEND_ONLY'); END;");
        migrationBuilder.Sql(
            "CREATE TRIGGER trg_plt_audit_checkpoint_company_insert BEFORE INSERT ON plt_audit_checkpoint " +
            "BEGIN SELECT RAISE(ABORT, 'COMPANY_MISMATCH') WHERE NOT EXISTS " +
            "(SELECT 1 FROM plt_company p WHERE p.company_id = NEW.company_id); END;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "plt_audit_checkpoint");
    }
}
