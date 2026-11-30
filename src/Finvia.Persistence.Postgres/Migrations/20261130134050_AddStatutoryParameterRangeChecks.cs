using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finvia.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class AddStatutoryParameterRangeChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The value types refuse these magnitudes in code (AD-15 §1.4); the database is the second
        // line. PostgreSQL stores the rate as numeric(9,6) and the amount as numeric(19,4), which are
        // wider than the portable domain, so both bounds are stated explicitly.
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter ADD CONSTRAINT CK_plt_statutory_parameter_rate_range " +
            "CHECK (value_rate IS NULL OR (value_rate BETWEEN -999.999999 AND 999.999999))");
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter ADD CONSTRAINT CK_plt_statutory_parameter_amount_range " +
            "CHECK (value_amount IS NULL OR " +
            "(value_amount BETWEEN -922337203685477.5807 AND 922337203685477.5807))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter DROP CONSTRAINT IF EXISTS CK_plt_statutory_parameter_rate_range");
        migrationBuilder.Sql(
            "ALTER TABLE plt_statutory_parameter DROP CONSTRAINT IF EXISTS CK_plt_statutory_parameter_amount_range");
    }
}
