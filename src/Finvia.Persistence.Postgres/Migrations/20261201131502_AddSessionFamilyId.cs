using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionFamilyId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "family_id",
                table: "sec_session",
                type: "character varying(26)",
                maxLength: 26,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("UPDATE sec_session SET family_id = session_id WHERE family_id = '';");

            migrationBuilder.CreateIndex(
                name: "IX_sec_session_company_id_family_id",
                table: "sec_session",
                columns: new[] { "company_id", "family_id" });

            migrationBuilder.CreateIndex(
                name: "IX_sec_session_company_id_refresh_token_hash",
                table: "sec_session",
                columns: new[] { "company_id", "refresh_token_hash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_sec_session_company_id_family_id",
                table: "sec_session");

            migrationBuilder.DropIndex(
                name: "IX_sec_session_company_id_refresh_token_hash",
                table: "sec_session");

            migrationBuilder.DropColumn(
                name: "family_id",
                table: "sec_session");
        }
    }
}
