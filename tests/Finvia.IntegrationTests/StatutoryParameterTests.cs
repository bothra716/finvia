using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;

namespace Finvia.IntegrationTests;

/// <summary>
/// The parameter store and its activation gate (<c>SR-1</c>…<c>SR-6</c>, <c>08</c> §7.4).
/// </summary>
public sealed class StatutoryParameterTests
{
    private const string RateCode = "GST.RATE.STANDARD";

    [Fact]
    public async Task A_draft_parameter_cannot_be_activated()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var draft = await store.AddDraftAsync(
            harness.OwnerId,
            "GST",
            RateCode,
            "Section 9(1) CGST Act",
            new DateOnly(2026, 4, 1),
            rate: Rate6.FromDecimal(18m));

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ActivateAsync(draft.ParameterId, harness.OwnerId));

        Assert.Equal(FinviaErrorCodes.StatutoryDomainNotVerified, refusal.Code);
    }

    [Fact]
    public async Task Activation_walks_the_gate_in_order()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var parameter = await store.AddDraftAsync(
            harness.OwnerId,
            "GST",
            RateCode,
            "Section 9(1) CGST Act",
            new DateOnly(2026, 4, 1),
            rate: Rate6.FromDecimal(18m),
            lItem: "L-03",
            fixtureId: "T-GST-001");

        await store.SignDomainAsync("GST", "IG-05/GST-2026-01", "L-01, L-02", harness.OwnerId);

        // The gate is ordered as 08 §7.4 states: the domain record, then the controlling L item, then
        // the citation, then the fixture.
        var openItem = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ActivateAsync(parameter.ParameterId, harness.OwnerId));
        Assert.Equal(FinviaErrorCodes.StatutoryLItemOpen, openItem.Code);

        await store.SignDomainAsync("GST", "IG-05/GST-2026-02", "L-01, L-02, L-03", harness.OwnerId);

        var uncited = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ActivateAsync(parameter.ParameterId, harness.OwnerId));
        Assert.Equal(FinviaErrorCodes.StatutoryParameterNotCited, uncited.Code);

        await store.CiteAsync(parameter.ParameterId, "Notification 01/2017-CT(R), Schedule II", "18% on specified goods");

        var unpromoted = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ActivateAsync(parameter.ParameterId, harness.OwnerId));
        Assert.Equal(FinviaErrorCodes.StatutoryFixtureNotPromoted, unpromoted.Code);

        await store.PromoteFixtureAsync(parameter.ParameterId);
        var active = await store.ActivateAsync(parameter.ParameterId, harness.OwnerId);

        Assert.Equal("active", active.Status);
        Assert.Equal(harness.OwnerId, active.ActivatedBy);
    }

    [Fact]
    public async Task Resolution_is_by_transaction_date_and_never_falls_back()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();
        var parameter = await store.AddDraftAsync(
            harness.OwnerId,
            "TDS",
            "TDS.194C.RATE.INDIVIDUAL",
            "Section 194C Income-tax Act",
            new DateOnly(2026, 4, 1),
            effectiveTo: new DateOnly(2026, 9, 30),
            rate: Rate6.FromDecimal(1m));

        await store.SignDomainAsync("TDS", "IG-05/TDS-2026-01", string.Empty, harness.OwnerId);
        await store.CiteAsync(parameter.ParameterId, "Finance Act 2026", "one per cent");
        await store.PromoteFixtureAsync(parameter.ParameterId);
        await store.ActivateAsync(parameter.ParameterId, harness.OwnerId);

        var resolved = await store.ResolveAsync("TDS", "TDS.194C.RATE.INDIVIDUAL", new DateOnly(2026, 7, 15));
        Assert.Equal(parameter.ParameterId, resolved.ParameterId);

        var superseded = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ResolveAsync("TDS", "TDS.194C.RATE.INDIVIDUAL", new DateOnly(2027, 1, 15)));
        Assert.Equal(FinviaErrorCodes.StatutoryParameterUnresolved, superseded.Code);
    }

    [Fact]
    public async Task An_overlapping_active_row_is_refused()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();

        await store.SignDomainAsync("PT", "IG-05/PT-2026-01", string.Empty, harness.OwnerId);

        var first = await store.AddDraftAsync(
            harness.OwnerId, "PT", "PT.MH.SLAB", "Maharashtra PT Act", new DateOnly(2026, 4, 1), rate: Rate6.FromDecimal(2m));
        await store.CiteAsync(first.ParameterId, "Maharashtra State Tax on Professions Act", "slab");
        await store.PromoteFixtureAsync(first.ParameterId);
        await store.ActivateAsync(first.ParameterId, harness.OwnerId);

        var overlapping = await store.AddDraftAsync(
            harness.OwnerId, "PT", "PT.MH.SLAB", "Maharashtra PT Act", new DateOnly(2026, 6, 1), rate: Rate6.FromDecimal(2.5m));
        await store.CiteAsync(overlapping.ParameterId, "Maharashtra State Tax on Professions Act", "slab");
        await store.PromoteFixtureAsync(overlapping.ParameterId);

        var conflict = await Assert.ThrowsAsync<FinviaDomainException>(
            () => store.ActivateAsync(overlapping.ParameterId, harness.OwnerId));

        Assert.Equal(FinviaErrorCodes.StatutoryParameterConflict, conflict.Code);
    }

    [Fact]
    public async Task A_parameter_carries_exactly_one_value_kind()
    {
        await using var harness = await PlatformHarness.CreateAsync();
        using var scope = harness.EnterCompanyScope();

        var store = harness.Get<StatutoryParameterStore>();

        var refusal = await Assert.ThrowsAsync<FinviaDomainException>(() => store.AddDraftAsync(
            harness.OwnerId,
            "GST",
            "GST.BAD",
            "Section 9(1)",
            new DateOnly(2026, 4, 1),
            rate: Rate6.FromDecimal(18m),
            amount: Money4.FromDecimal(1000m)));

        Assert.Equal(FinviaErrorCodes.StatutoryParameterValueInvalid, refusal.Code);
    }
}
