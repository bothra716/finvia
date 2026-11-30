using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.IntegrationTests;

/// <summary>
/// Company isolation, checked at both layers that can fail independently: the query filter and the
/// database (08 §2.1 layers 2 and 3, §2.5 for SQLite).
/// </summary>
public sealed class IsolationTests
{
    [Fact]
    public async Task A_query_returns_only_the_scoped_company()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        var otherCompany = await harness.AddOtherCompanyAsync("OTHER");

        using (harness.Get<Finvia.Persistence.Tenancy.CompanyScope>().Enter(otherCompany))
        {
            await harness.Get<PeriodService>().CreateAsync(
                "2026-27",
                new DateOnly(2026, 4, 1),
                new DateOnly(2027, 3, 31));
        }

        using var scope = harness.EnterCompanyScope();

        var visible = await harness.Get<FinviaDbContext>().Set<CompanyPeriod>().ToListAsync();

        var single = Assert.Single(visible);
        Assert.Equal(harness.CompanyId, single.CompanyId);
    }

    [Fact]
    public async Task A_row_stamped_with_another_company_is_refused_before_it_is_written()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        var otherCompany = await harness.AddOtherCompanyAsync("OTHER");

        using var scope = harness.EnterCompanyScope();
        var db = harness.Get<FinviaDbContext>();

        db.Add(new CompanyPeriod
        {
            CompanyId = otherCompany,
            PeriodId = Ulid.New(),
            PeriodName = "wrong",
            PeriodStart = new DateOnly(2028, 4, 1),
            PeriodEnd = new DateOnly(2029, 3, 31),
        });

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => db.SaveChangesAsync());

        Assert.Equal(FinviaErrorCodes.CompanyMismatch, refusal.Code);
    }

    [Fact]
    public async Task A_raw_insert_for_a_company_that_does_not_exist_fails_at_the_database()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var db = harness.Get<FinviaDbContext>();
        var foreignKey = Ulid.New().Value;
        var periodId = Ulid.New().Value;

        // The trigger and the composite foreign key both refuse this; the point is that the refusal
        // happens in the database, with no application code in the path.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO plt_company_period (company_id, period_id, period_name, period_start, period_end, is_locked) VALUES ({foreignKey}, {periodId}, 'foreign', '2026-04-01', '2027-03-31', 0)"));

        Assert.True(
            failure.Message.Contains("COMPANY_MISMATCH", StringComparison.Ordinal) ||
            failure.Message.Contains("FOREIGN KEY", StringComparison.Ordinal),
            failure.Message);
    }

    [Fact]
    public async Task A_company_code_cannot_be_reused_across_companies()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        await harness.AddOtherCompanyAsync("OTHER");

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => harness.AddOtherCompanyAsync("OTHER"));

        Assert.Equal(FinviaErrorCodes.DuplicateKey, refusal.Code);
    }

    [Fact]
    public async Task An_unset_scope_is_a_refusal_not_a_wildcard()
    {
        await using var harness = await PlatformHarness.CreateAsync();

        var db = harness.Get<FinviaDbContext>();

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => db.Set<CompanyPeriod>().ToListAsync());

        Assert.Equal(FinviaErrorCodes.CompanyScopeRequired, refusal.Code);
    }
}
