using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddCommandIdempotencyRequestHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "request_hash",
                table: "plt_command_idempotency",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "request_hash",
                table: "plt_command_idempotency");
        }
    }
}
