using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.AcceptanceTests;

/// <summary>
/// The M1 pipeline over HTTP, against the real host: sign in, apply a command, replay it, and be
/// refused without a token or without the permission.
/// </summary>
public sealed class CommandApiTests : IClassFixture<FinviaApiFactory>, IAsyncLifetime
{
    private readonly FinviaApiFactory _factory;
    private Ulid _companyId;
    private string _username = string.Empty;

    public CommandApiTests(FinviaApiFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        var companyId = Ulid.New();
        var ownerId = Ulid.New();
        _username = $"owner-{Guid.NewGuid():N}"[..18];

        var companyScope = services.GetRequiredService<CompanyScope>();
        using (companyScope.Enter(companyId))
        {
            await services.GetRequiredService<CompanyService>().CreateAsync(
                companyId,
                $"API-{Guid.NewGuid():N}"[..16],
                "API Company",
                new DateOnly(2026, 4, 1),
                ownerId);
        }

        await services.GetRequiredService<UserAccountService>().CreateAsync(
            ownerId,
            _username,
            "Owner!Passw0rd",
            ownerId);

        using (companyScope.Enter(companyId))
        {
            var roles = services.GetRequiredService<RoleService>();
            var role = await roles.CreateAsync("owner", Permissions.All);
            await roles.AssignAsync(ownerId, role.RoleId);

            await services.GetRequiredService<PeriodService>().CreateAsync(
                "2026-27",
                new DateOnly(2026, 4, 1),
                new DateOnly(2027, 3, 31));
        }

        _companyId = companyId;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_signed_in_command_is_applied_once_and_the_replay_reports_it()
    {
        using var client = _factory.CreateClient();
        var token = await SignInAsync(client);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var commandId = Ulid.New().Value;
        var body = new { commandId, message = "api", postingDate = "2026-05-01" };

        var first = await client.PostAsJsonAsync(new Uri("/api/ping", UriKind.Relative), body);
        var replay = await client.PostAsJsonAsync(new Uri("/api/ping", UriKind.Relative), body);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        var firstPayload = await first.Content.ReadFromJsonAsync<PingPayload>();
        var replayPayload = await replay.Content.ReadFromJsonAsync<PingPayload>();

        Assert.NotNull(firstPayload);
        Assert.NotNull(replayPayload);
        Assert.False(firstPayload.Replayed);
        Assert.True(replayPayload.Replayed);
        Assert.Equal("2026-27", firstPayload.Period);
        Assert.Equal(firstPayload.AppliedAt, replayPayload.AppliedAt);
    }

    [Fact]
    public async Task A_command_without_a_token_is_refused()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            new Uri("/api/ping", UriKind.Relative),
            new { commandId = Ulid.New().Value, message = "anonymous", postingDate = "2026-05-01" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_wrong_password_is_refused_without_saying_which_field_was_wrong()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username = _username, password = "not-the-password", companyId = _companyId.Value }); // secret-scan:allow deliberate wrong password

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>();
        Assert.NotNull(payload);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", payload.Code);
    }

    [Fact]
    public async Task Posting_outside_the_period_is_refused_with_its_code()
    {
        using var client = _factory.CreateClient();
        var token = await SignInAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.PostAsJsonAsync(
            new Uri("/api/ping", UriKind.Relative),
            new { commandId = Ulid.New().Value, message = "late", postingDate = "2030-05-01" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>();
        Assert.NotNull(payload);
        Assert.Equal("PERIOD_NOT_FOUND", payload.Code);
    }

    [Fact]
    public async Task A_session_renews_and_the_previous_refresh_token_is_refused()
    {
        using var client = _factory.CreateClient();
        var token = await SignInAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var login = await client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username = _username, password = "Owner!Passw0rd", companyId = _companyId.Value }); // secret-scan:allow fixture password for a throwaway account
        var started = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(started);
        Assert.NotEmpty(started.RefreshToken);

        using var renewal = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = started.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);

        var renewed = await renewal.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(renewed);
        Assert.NotEqual(started.RefreshToken, renewed.RefreshToken);
        Assert.NotEmpty(renewed.AccessToken);

        using var replay = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = started.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", renewed.AccessToken);
        using var ping = await client.PostAsJsonAsync(
            new Uri("/api/ping", UriKind.Relative),
            new { commandId = Ulid.New().Value, message = "renewed", postingDate = "2026-05-01" });
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
    }

    [Fact]
    public async Task Replaying_a_refresh_token_over_http_revokes_the_token_family()
    {
        using var client = _factory.CreateClient();

        using var login = await client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username = _username, password = "Owner!Passw0rd", companyId = _companyId.Value }); // secret-scan:allow fixture password for a throwaway account
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var started = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(started);

        using var renewal = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = started.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        var renewed = await renewal.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(renewed);

        // Replaying the already-rotated token must fail and revoke the entire family.
        using var replay = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = started.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        // The legitimate descendant token in the same family must now also be refused.
        using var descendant = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = renewed.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, descendant.StatusCode);
    }

    [Fact]
    public async Task Concurrent_refresh_over_http_allows_at_most_one_winner_and_revokes_family()
    {
        using var client = _factory.CreateClient();

        using var login = await client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username = _username, password = "Owner!Passw0rd", companyId = _companyId.Value }); // secret-scan:allow fixture password for a throwaway account
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var started = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(started);

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(HttpStatusCode Status, LoginPayload? Body)> TryRefreshAsync()
        {
            await barrier.Task;
            using var concurrentClient = _factory.CreateClient();
            using var response = await concurrentClient.PostAsJsonAsync(
                new Uri("/api/session/refresh", UriKind.Relative),
                new { refreshToken = started.RefreshToken });

            var body = response.StatusCode == HttpStatusCode.OK
                ? await response.Content.ReadFromJsonAsync<LoginPayload>()
                : null;

            return (response.StatusCode, body);
        }

        var tasks = new[] { TryRefreshAsync(), TryRefreshAsync(), TryRefreshAsync() };
        barrier.SetResult();
        var results = await Task.WhenAll(tasks);

        var winners = results.Where(r => r.Status == HttpStatusCode.OK).ToList();
        var losers = results.Where(r => r.Status == HttpStatusCode.Unauthorized).ToList();

        Assert.Single(winners);
        Assert.Equal(2, losers.Count);

        using var descendant = await client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = winners[0].Body!.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, descendant.StatusCode);
    }

    private async Task<string> SignInAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username = _username, password = "Owner!Passw0rd", companyId = _companyId.Value }); // secret-scan:allow fixture password for a throwaway account

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(payload);

        return payload.AccessToken;
    }

    internal sealed record LoginPayload(
        string AccessToken,
        int ExpiresInSeconds,
        IReadOnlyList<string> Permissions,
        string RefreshToken,
        DateTimeOffset RefreshExpiresAt);

    internal sealed record PingPayload(bool Replayed, string Message, string Period, DateTimeOffset AppliedAt);

    internal sealed record ErrorPayload(string Code, string Message);
}
