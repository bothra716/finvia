using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Finvia.Api.Startup;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Finvia.IntegrationTests;

/// <summary>
/// Real HTTP API integration tests against PostgreSQL under separated roles: <c>finvia_owner</c>
/// migrates the schema, and the API process runs exclusively as <c>finvia_app</c> without
/// migration-history access or owner credentials.
/// </summary>
[Collection("postgres-roles")]
public sealed class PostgresApiIntegrationTests
{
    private static string RuntimeConnectionString =>
        Environment.GetEnvironmentVariable("FINVIA_POSTGRES") ?? string.Empty;

    private static string OwnerConnectionString =>
        Environment.GetEnvironmentVariable("FINVIA_POSTGRES_OWNER") ?? string.Empty;

    [SkippableFact]
    public async Task Api_starts_under_runtime_role_without_migration_privileges_and_serves_ready()
    {
        RequireSeparatedRoles();

        await using var harness = await PlatformHarness.CreateAsync(
            PersistenceProvider.PostgreSql,
            RuntimeConnectionString);

        await using var api = await StartApiAsync(RuntimeConnectionString);

        using var live = await api.Client.GetAsync(new Uri("/health/live", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        using var ready = await api.Client.GetAsync(new Uri("/health/ready", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [SkippableFact]
    public async Task Session_login_refresh_ping_and_logout_work_under_rls_and_isolate_pooled_connections()
    {
        RequireSeparatedRoles();

        await using var harness = await PlatformHarness.CreateAsync(
            PersistenceProvider.PostgreSql,
            RuntimeConnectionString);

        var (username, password) = await CreateUserWithOwnerRoleAsync(harness);

        await using var api = await StartApiAsync(RuntimeConnectionString);

        using var loginResponse = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username, password, companyId = harness.CompanyId.Value });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var login = await loginResponse.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(login);
        Assert.NotEmpty(login.Permissions);
        Assert.NotEmpty(login.AccessToken);
        Assert.NotEmpty(login.RefreshToken);

        // Verify pooled connection does not retain app.company_id after login.
        await AssertPooledConnectionHasNoCompanyContextAsync(RuntimeConnectionString);

        using var pingClient = new HttpClient { BaseAddress = api.Client.BaseAddress };
        pingClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var commandId = Ulid.New().Value;
        using var ping1 = await pingClient.PostAsJsonAsync(
            new Uri("/api/ping", UriKind.Relative),
            new { commandId, message = "pg-api", postingDate = "2026-05-01" });
        Assert.Equal(HttpStatusCode.OK, ping1.StatusCode);
        var ping1Body = await ping1.Content.ReadFromJsonAsync<PingPayload>();
        Assert.NotNull(ping1Body);
        Assert.False(ping1Body.Replayed);

        using var ping2 = await pingClient.PostAsJsonAsync(
            new Uri("/api/ping", UriKind.Relative),
            new { commandId, message = "pg-api", postingDate = "2026-05-01" });
        Assert.Equal(HttpStatusCode.OK, ping2.StatusCode);
        var ping2Body = await ping2.Content.ReadFromJsonAsync<PingPayload>();
        Assert.NotNull(ping2Body);
        Assert.True(ping2Body.Replayed);

        using var refreshResponse = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var refreshed = await refreshResponse.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(refreshed);
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);

        await AssertPooledConnectionHasNoCompanyContextAsync(RuntimeConnectionString);

        using var logoutResponse = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/logout", UriKind.Relative),
            new { refreshToken = refreshed.RefreshToken });
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        using var afterLogout = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = refreshed.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [SkippableFact]
    public async Task Concurrent_refresh_and_replay_over_http_revoke_token_family_on_postgresql()
    {
        RequireSeparatedRoles();

        await using var harness = await PlatformHarness.CreateAsync(
            PersistenceProvider.PostgreSql,
            RuntimeConnectionString);

        var (username, password) = await CreateUserWithOwnerRoleAsync(harness);

        await using var api = await StartApiAsync(RuntimeConnectionString);

        using var loginResponse = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/login", UriKind.Relative),
            new { username, password, companyId = harness.CompanyId.Value });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(login);

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<(HttpStatusCode Status, LoginPayload? Body)> TryRefreshAsync()
        {
            await barrier.Task;
            using var response = await api.Client.PostAsJsonAsync(
                new Uri("/api/session/refresh", UriKind.Relative),
                new { refreshToken = login.RefreshToken });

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

        // The winning descendant token must also be revoked due to family replay detection.
        using var descendant = await api.Client.PostAsJsonAsync(
            new Uri("/api/session/refresh", UriKind.Relative),
            new { refreshToken = winners[0].Body!.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, descendant.StatusCode);
    }

    private static void RequireSeparatedRoles()
    {
        Skip.If(
            string.IsNullOrWhiteSpace(RuntimeConnectionString) || string.IsNullOrWhiteSpace(OwnerConnectionString),
            "FINVIA_POSTGRES and FINVIA_POSTGRES_OWNER must both be set to run separated-role PostgreSQL API tests.");
    }

    private static async Task<(string Username, string Password)> CreateUserWithOwnerRoleAsync(PlatformHarness harness)
    {
        var userId = Ulid.New();
        var username = $"api-{Guid.NewGuid():N}"[..18];
        const string password = "Owner!Passw0rd"; // secret-scan:allow fixture password for a throwaway account

        await harness.Get<UserAccountService>().CreateAsync(userId, username, password, harness.OwnerId);

        await harness.InCompanyAsync(
            harness.CompanyId,
            async () =>
            {
                var roles = harness.Get<RoleService>();
                var role = await roles.CreateAsync($"api-owner-{Guid.NewGuid():N}"[..20], Permissions.All);
                await roles.AssignAsync(userId, role.RoleId);
            });

        return (username, password);
    }

    private static async Task AssertPooledConnectionHasNoCompanyContextAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT NULLIF(current_setting('app.company_id', true), '')";
        var value = await cmd.ExecuteScalarAsync();
        Assert.True(value is null or DBNull, $"Expected pooled connection to have no app.company_id, but saw '{value}'.");
    }

    private static async Task<RunningApi> StartApiAsync(string runtimeConnectionString)
    {
        var app = ApiHost.Build(
        [
            "--urls", "http://127.0.0.1:0",
            "--Finvia:Provider", "postgres",
            "--Finvia:ConnectionString", runtimeConnectionString,
        ]);

        await app.StartAsync();

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        var address = Assert.Single(addresses!.Addresses);
        var client = new HttpClient { BaseAddress = new Uri(address) };
        return new RunningApi(app, client);
    }

    private sealed class RunningApi : IAsyncDisposable
    {
        private readonly WebApplication _app;
        public HttpClient Client { get; }

        public RunningApi(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed record LoginPayload(
        string AccessToken,
        int ExpiresInSeconds,
        IReadOnlyList<string> Permissions,
        string RefreshToken,
        DateTimeOffset RefreshExpiresAt);

    private sealed record PingPayload(bool Replayed, string Message, string Period, DateTimeOffset AppliedAt);
}
