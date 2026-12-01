using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Sqlite.Migrations;

/// <inheritdoc />
public partial class AddStatutoryParameterRangeChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The value types already refuse a rate outside ±999.999999 (AD-15 §1.4); the database is the
        // second line, so a raw client or an import cannot store a value the product considers
        // impossible. SQLite keeps the rate as an integer scaled by 10^6, so the bound is integral.
        // The amount is a 64-bit integer here, so every value it can hold already lies inside the
        // portable money domain and needs no constraint.
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter ADD CONSTRAINT CK_plt_statutory_parameter_rate_range " +
            "CHECK (value_rate IS NULL OR (value_rate BETWEEN -999999999 AND 999999999))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter DROP CONSTRAINT IF EXISTS CK_plt_statutory_parameter_rate_range");
    }
}
