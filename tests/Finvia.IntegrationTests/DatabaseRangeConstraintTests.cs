using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.IntegrationTests;

/// <summary>
/// The financial range check exists in the schema, not only in the value types (AD-15 §1.4).
/// </summary>
public sealed class DatabaseRangeConstraintTests
{
    [Fact]
    public async Task The_database_refuses_a_rate_outside_the_portable_domain()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var companyId = harness.CompanyId;

        // 1_000_000 scaled units is 1.0 at scale 6, well inside the check; 1_000_000_000 is 1000 and is
        // outside ±999.999999, which Rate6 refuses in code.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO plt_statutory_parameter (company_id, parameter_id, domain, code, section_ref, jurisdiction, effective_from, value_rate, status, fixture_promoted, created_at, created_by) VALUES ({companyId.Value}, '01HZZZZZZZZZZZZZZZZZZZZZZZ', 'GST', 'GST.RATE.RANGE', 'S9', 'IN', '2026-04-01', 1000000000, 'draft', 0, '2026-04-01T00:00:00+00:00', {harness.OwnerId.Value})"));

        Assert.Contains("CK_plt_statutory_parameter_rate_range", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_database_refuses_an_amount_outside_the_portable_domain()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var companyId = harness.CompanyId;

        // long.MinValue (-9223372036854775808) is outside the symmetric portable domain ±922337203685477.5807.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO plt_statutory_parameter (company_id, parameter_id, domain, code, section_ref, jurisdiction, effective_from, value_amount, status, fixture_promoted, created_at, created_by) VALUES ({companyId.Value}, '01HZZZZZZZZZZZZZZZZZZZZZZY', 'TDS', 'TDS.AMT.RANGE', 'S194C', 'IN', '2026-04-01', -9223372036854775808, 'draft', 0, '2026-04-01T00:00:00+00:00', {harness.OwnerId.Value})"));

        Assert.Contains("CK_plt_statutory_parameter_amount_range", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rate_inside_the_domain_is_stored_and_read_back_exactly()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var parameter = new StatutoryParameter
        {
            CompanyId = harness.CompanyId,
            ParameterId = Ulid.New(),
            Domain = "GST",
            Code = "GST.RATE.RANGE.OK",
            SectionRef = "Section 9(1)",
            Jurisdiction = "IN",
            EffectiveFrom = new DateOnly(2026, 4, 1),
            ValueRate = Rate6.FromDecimal(18.5m),
            Status = "draft",
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = harness.OwnerId,
        };

        db.Add(parameter);
        await db.SaveChangesAsync();

        var stored = await db.Set<StatutoryParameter>()
            .SingleAsync(candidate => candidate.ParameterId == parameter.ParameterId);

        Assert.Equal(Rate6.FromDecimal(18.5m), stored.ValueRate);
    }
}
