using Finvia.Api.Startup;

var app = ApiHost.Build(args);

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase) ||
    string.Equals(app.Configuration["Finvia:MigrateOnly"], "true", StringComparison.OrdinalIgnoreCase))
{
    // Migrations are an explicit, owner-privileged step separated from runtime API startup so the
    // application role never requires migration-history access or owner credentials (08 §2.3).
    await app.Services.MigrateAsync();
    return;
}

if (args.Contains("--verify-audit", StringComparer.OrdinalIgnoreCase))
{
    Environment.ExitCode = await AuditVerificationCommand.RunAsync(app.Services, args);
    return;
}

await app.RunAsync();

/// <summary>
/// Entry point marker. Declared <c>partial</c> so integration and acceptance tests can host the
/// API in-process without duplicating its composition.
/// </summary>
public sealed partial class Program
{
}
