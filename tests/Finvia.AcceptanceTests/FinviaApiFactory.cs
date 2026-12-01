using Finvia.Api.Startup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;

namespace Finvia.AcceptanceTests;

/// <summary>
/// Hosts the real API in-process against a temporary SQLite database.
/// </summary>
/// <remarks>
/// The test host runs the same composition and the same migrations the production host runs, so an
/// acceptance test failure means the wired application is wrong, not that the test double is.
/// </remarks>
public sealed class FinviaApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Gets the database file backing this host.</summary>
    public string DatabasePath { get; } = Path.Combine(Path.GetTempPath(), $"finvia-api-{Guid.NewGuid():N}.db");

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting("Finvia:Provider", "sqlite");
        builder.UseSetting("Finvia:ConnectionString", $"Data Source={DatabasePath};Foreign Keys=True");
    }

    /// <inheritdoc />
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        host.Services.MigrateAsync().GetAwaiter().GetResult();
        return host;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
        {
            return;
        }

        SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { string.Empty, "-shm", "-wal" })
        {
            var path = DatabasePath + suffix;
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
