using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Sqlite.Migrations;

/// <inheritdoc />
public partial class AddStatutoryParameterAmountRangeCheck : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // SQLite 64-bit INTEGER can store long.MinValue (-9223372036854775808), which is outside the
        // symmetric portable domain ±922337203685477.5807 (±9223372036854775807 minor units).
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter ADD CONSTRAINT CK_plt_statutory_parameter_amount_range " +
            "CHECK (value_amount IS NULL OR (value_amount BETWEEN -9223372036854775807 AND 9223372036854775807))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter DROP CONSTRAINT IF EXISTS CK_plt_statutory_parameter_amount_range");
    }
}
