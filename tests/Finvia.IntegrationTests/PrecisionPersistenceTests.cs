using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.IntegrationTests;

/// <summary>
/// Money survives the database exactly, and is stored in the representation the addendum requires
/// (<c>08</c> §1.2): scaled integers on SQLite, never TEXT, never REAL.
/// </summary>
public sealed class PrecisionPersistenceTests
{
    [Fact]
    public async Task A_money_amount_round_trips_exactly()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var threshold = await store.AddDraftAsync(
            harness.OwnerId,
            "TDS",
            "TDS.194C.THRESHOLD",
            "Section 194C Income-tax Act",
            new DateOnly(2026, 4, 1),
            amount: Money4.FromDecimal(1_234_567.8901m));

        var db = harness.Get<FinviaDbContext>();
        db.ChangeTracker.Clear();

        var reloaded = await db.Set<StatutoryParameter>().SingleAsync(parameter => parameter.ParameterId == threshold.ParameterId);

        Assert.Equal(Money4.FromDecimal(1_234_567.8901m), reloaded.ValueAmount);
        Assert.Equal(12_345_678_901, reloaded.ValueAmount!.Value.MinorUnits);
    }

    [Fact]
    public async Task A_rate_round_trips_exactly()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var rate = await store.AddDraftAsync(
            harness.OwnerId,
            "GST",
            "GST.RATE.STANDARD",
            "Section 9(1) CGST Act",
            new DateOnly(2026, 4, 1),
            rate: Rate6.FromDecimal(18.000001m));

        var db = harness.Get<FinviaDbContext>();
        db.ChangeTracker.Clear();

        var reloaded = await db.Set<StatutoryParameter>().SingleAsync(parameter => parameter.ParameterId == rate.ParameterId);

        Assert.Equal(Rate6.FromDecimal(18.000001m), reloaded.ValueRate);
        Assert.Equal(18_000_001, reloaded.ValueRate!.Value.MicroUnits);
    }

    [Fact]
    public async Task Money_columns_are_scaled_integers_not_text_or_real()
    {
        await using var harness = await PlatformHarness.CreateAsync();

        var db = harness.Get<FinviaDbContext>();
        var types = await ReadColumnTypesAsync(db, "plt_statutory_parameter");

        Assert.Equal("INTEGER", types["value_rate"]);
        Assert.Equal("INTEGER", types["value_amount"]);
    }

    [Fact]
    public async Task Ordering_and_aggregation_use_numeric_order()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var values = new[] { 1000m, 900m, -1500m, 0m };

        foreach (var (value, index) in values.Select((value, index) => (value, index)))
        {
            await store.AddDraftAsync(
                harness.OwnerId,
                "TDS",
                $"TDS.ORDER.{index}",
                "Section 194C",
                new DateOnly(2026, 4, 1),
                amount: Money4.FromDecimal(value));
        }

        var db = harness.Get<FinviaDbContext>();

        var ascending = await db
            .Set<StatutoryParameter>()
            .OrderBy(parameter => parameter.ValueAmount)
            .Select(parameter => parameter.ValueAmount!.Value.Amount)
            .ToListAsync();

        Assert.Equal([-1500m, 0m, 900m, 1000m], ascending);
    }

    private static async Task<Dictionary<string, string>> ReadColumnTypesAsync(FinviaDbContext db, string table)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info('{table}')";

        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            types[reader.GetString(reader.GetOrdinal("name"))] = reader.GetString(reader.GetOrdinal("type"));
        }

        return types;
    }
}
