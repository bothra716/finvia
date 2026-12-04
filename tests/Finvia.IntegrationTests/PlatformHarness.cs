using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Modules.Platform;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Modules.Security;
using Finvia.Modules.Security.Identity;
using Finvia.Persistence;
using Finvia.Persistence.Providers;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Finvia.IntegrationTests;

/// <summary>
/// A real company database of either provider, migrated and composed exactly as the host composes it.
/// </summary>
/// <remarks>
/// No mocks of persistence: the tests exercise the same context, mappings, migrations, triggers, row
/// policies and command pipeline the API uses. On PostgreSQL the seed steps run inside a transaction
/// that sets <c>app.company_id</c>, because the rows are written by the harness rather than by the bus.
/// </remarks>
public sealed class PlatformHarness : IAsyncDisposable
{
    private readonly string? _databasePath;
    private readonly PersistenceProvider _provider;
    private readonly string _runtimeConnectionString;
    private readonly string? _migrationOwnerConnectionString;
    private readonly ServiceProvider _root;
    private readonly IServiceScope _scope;

    private PlatformHarness(
        string? databasePath,
        PersistenceProvider provider,
        string runtimeConnectionString,
        string? migrationOwnerConnectionString,
        ServiceProvider root,
        IServiceScope scope)
    {
        _databasePath = databasePath;
        _provider = provider;
        _runtimeConnectionString = runtimeConnectionString;
        _migrationOwnerConnectionString = migrationOwnerConnectionString;
        _root = root;
        _scope = scope;
    }

    /// <summary>Gets the connection string the application runs on.</summary>
    public string RuntimeConnectionString => _runtimeConnectionString;

    /// <summary>Gets the connection string the migration owner runs on, when roles are separated.</summary>
    public string? MigrationOwnerConnectionString => _migrationOwnerConnectionString;

    /// <summary>
    /// Gets a value indicating whether the schema owner and the runtime role are different roles.
    /// </summary>
    /// <remarks>
    /// Only the separated posture can prove anything about privilege boundaries: when one role does both
    /// jobs there is no boundary to test.
    /// </remarks>
    public bool HasSeparatedRoles => _migrationOwnerConnectionString is not null;

    /// <summary>Gets the company the harness acts for.</summary>
    public Ulid CompanyId { get; private set; }

    /// <summary>Gets the owner's user identity.</summary>
    public Ulid OwnerId { get; private set; }

    /// <summary>Gets a scope holding every declared permission.</summary>
    public CommandContext OwnerContext => new(CompanyId, OwnerId, Permissions.All.ToHashSet(StringComparer.Ordinal));

    /// <summary>Gets a scope holding no permissions.</summary>
    public CommandContext UnprivilegedContext => new(CompanyId, OwnerId, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>Gets the harness's service provider.</summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    /// <summary>Creates and migrates a fresh SQLite company database.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ready harness.</returns>
    public static Task<PlatformHarness> CreateAsync(CancellationToken cancellationToken = default) =>
        CreateAsync(PersistenceProvider.Sqlite, connectionString: null, cancellationToken);

    /// <summary>Creates and migrates a fresh company database on a provider.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="connectionString">The connection string; a temporary file is used when omitted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ready harness.</returns>
    public static Task<PlatformHarness> CreateAsync(
        PersistenceProvider provider,
        string? connectionString,
        CancellationToken cancellationToken = default) =>
        CreateCoreAsync(provider, connectionString, applyMigrations: true, [], cancellationToken);

    // The focused PostgreSQL tests use only a runtime connection to a preprovisioned schema.
    internal static Task<PlatformHarness> CreateForKernelVerificationAsync(
        PersistenceProvider provider,
        string connectionString,
        params IInterceptor[] interceptors) =>
        CreateCoreAsync(provider, connectionString, provider == PersistenceProvider.Sqlite, interceptors, default);

    private static async Task<PlatformHarness> CreateCoreAsync(
        PersistenceProvider provider,
        string? connectionString,
        bool applyMigrations,
        IInterceptor[] interceptors,
        CancellationToken cancellationToken)
    {
        var databasePath = connectionString is null
            ? Path.Combine(Path.GetTempPath(), $"finvia-m1-{Guid.NewGuid():N}.db")
            : null;

        var effectiveConnectionString = connectionString
            ?? $"Data Source={databasePath};Foreign Keys=True";

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFinviaPersistence(provider, effectiveConnectionString);
        if (interceptors.Length > 0)
        {
            services.AddDbContext<FinviaDbContext>(options => options.AddInterceptors(interceptors));
        }

        services.AddPlatformModule();
        services.AddSecurityModule();

        var migrationConnectionString = applyMigrations
            ? MigrationConnectionString(provider, effectiveConnectionString)
            : effectiveConnectionString;
        var separated = !string.Equals(migrationConnectionString, effectiveConnectionString, StringComparison.Ordinal);

        var root = services.BuildServiceProvider();
        var scope = root.CreateScope();
        var harness = new PlatformHarness(
            databasePath,
            provider,
            effectiveConnectionString,
            separated ? migrationConnectionString : null,
            root,
            scope);

        try
        {
            await harness.InitializeAsync(applyMigrations, migrationConnectionString, cancellationToken);
            return harness;
        }
        catch
        {
            await harness.DisposeAsync();
            throw;
        }
    }

    private async Task InitializeAsync(bool applyMigrations, string migrationConnectionString, CancellationToken cancellationToken)
    {
        if (HasSeparatedRoles)
        {
            // Schema changes belong to the migration role; everything after this point runs as the
            // runtime role, which owns nothing (08 §2.3 layer 5).
            await MigrateWithRoleAsync(_provider, migrationConnectionString, cancellationToken);
        }
        else if (applyMigrations)
        {
            await Get<FinviaDbContext>().Database.MigrateAsync(cancellationToken);
        }

        OwnerId = Ulid.New();
        CompanyId = Ulid.New();

        await SeedAsync(
            CompanyId,
            async () => await Get<CompanyService>().CreateAsync(
                CompanyId,
                $"TEST-{Guid.NewGuid():N}"[..16],
                "Test Company",
                new DateOnly(2026, 4, 1),
                OwnerId,
                cancellationToken),
            cancellationToken);

        await Get<UserAccountService>().CreateAsync(
            OwnerId,
            $"owner-{Guid.NewGuid():N}"[..18],
            "Owner!Passw0rd",
            OwnerId,
            cancellationToken);

        await SeedAsync(
            CompanyId,
            async () =>
            {
                var role = await Get<RoleService>().CreateAsync("owner", Permissions.All, cancellationToken);
                await Get<RoleService>().AssignAsync(OwnerId, role.RoleId, cancellationToken);
                await Get<PeriodService>().CreateAsync(
                    "2026-27",
                    new DateOnly(2026, 4, 1),
                    new DateOnly(2027, 3, 31),
                    cancellationToken);
            },
            cancellationToken);
    }

    /// <summary>Resolves a service from the harness scope.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The service.</returns>
    public T Get<T>()
        where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>Enters the company's scope until the handle is disposed.</summary>
    /// <returns>The scope handle.</returns>
    public IDisposable EnterCompanyScope() => Get<CompanyScope>().Enter(CompanyId);

    /// <summary>Registers a second company, isolated from the first.</summary>
    /// <param name="code">Its code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The other company's identity.</returns>
    public async Task<Ulid> AddOtherCompanyAsync(string code, CancellationToken cancellationToken = default)
    {
        var companyId = Ulid.New();

        await SeedAsync(
            companyId,
            async () => await Get<CompanyService>().CreateAsync(
                companyId,
                code,
                $"Company {code}",
                new DateOnly(2026, 4, 1),
                OwnerId,
                cancellationToken),
            cancellationToken);

        return companyId;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _scope.Dispose();
        await _root.DisposeAsync();

        if (_databasePath is null)
        {
            return;
        }

        // SQLite pools connections, so the file is still held until the pool is drained. Cleanup of a
        // temp file is best effort: a failed delete must not fail an otherwise passing test.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { string.Empty, "-shm", "-wal" })
        {
            var path = _databasePath + suffix;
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

    /// <summary>Gets the connection string that schema changes are applied on.</summary>
    /// <remarks>
    /// When <c>FINVIA_POSTGRES_OWNER</c> is set, migrations run as the designated owner and every other
    /// operation uses the runtime role, which is the separation <c>08</c> §2.3 requires. Without it a
    /// single role does both, which is the posture the suite was originally verified against.
    /// </remarks>
    /// <param name="provider">The provider.</param>
    /// <param name="connectionString">The runtime connection string.</param>
    /// <returns>The connection string migrations run on.</returns>
    private static string MigrationConnectionString(PersistenceProvider provider, string connectionString)
    {
        if (provider != PersistenceProvider.PostgreSql)
        {
            return connectionString;
        }

        var owner = Environment.GetEnvironmentVariable("FINVIA_POSTGRES_OWNER");
        return string.IsNullOrWhiteSpace(owner) ? connectionString : owner;
    }

    /// <summary>Applies migrations with the migration role, in a provider of its own.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="connectionString">The migration role's connection string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    private static async Task MigrateWithRoleAsync(
        PersistenceProvider provider,
        string connectionString,
        CancellationToken cancellationToken)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFinviaPersistence(provider, connectionString);
        services.AddPlatformModule();
        services.AddSecurityModule();

        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<FinviaDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>Opens a session on the migration-owner connection.</summary>
    /// <remarks>
    /// Used only by tests that model a privileged attacker: dropping a trigger or disabling a policy
    /// requires object ownership, which the runtime role does not have by design. In the single-role
    /// posture this is the runtime connection, so the same test runs either way.
    /// </remarks>
    /// <returns>The session, which must be disposed.</returns>
    public MigrationOwnerSession CreateMigrationOwnerSession()
    {
        var connectionString = _migrationOwnerConnectionString ?? _runtimeConnectionString;

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFinviaPersistence(_provider, connectionString);
        services.AddPlatformModule();
        services.AddSecurityModule();

        var root = services.BuildServiceProvider();
        return new MigrationOwnerSession(root, root.CreateScope());
    }

    /// <summary>
    /// Runs work as one company, inside the transaction that carries the company context.
    /// </summary>
    /// <remarks>
    /// On PostgreSQL the row-level-security policy reads <c>app.company_id</c>, which is set with
    /// <c>set_config(..., is_local: true)</c> inside a transaction, exactly as the command bus does it.
    /// Any database work that is not issued by the bus therefore needs this wrapper, including reads:
    /// an unset scope returns no rows by design.
    /// </remarks>
    /// <param name="companyId">The company to act as.</param>
    /// <param name="action">The work.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the work has committed.</returns>
    public Task InCompanyAsync(Ulid companyId, Func<Task> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return SeedAsync(companyId, action, cancellationToken);
    }

    private async Task SeedAsync(Ulid companyId, Func<Task> action, CancellationToken cancellationToken)
    {
        using var scope = Get<CompanyScope>().Enter(companyId);

        if (_provider == PersistenceProvider.Sqlite)
        {
            await action();
            return;
        }

        var db = Get<FinviaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // set_config(..., is_local: true) is the parameterisable equivalent of SET LOCAL; PostgreSQL
        // rejects a bind parameter inside a SET statement.
        await db.Database.ExecuteSqlAsync(
            $"SELECT set_config('app.company_id', {companyId.Value}, true)",
            cancellationToken);

        await action();
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>A session on the migration-owner connection, used by privileged-attacker tests.</summary>
public sealed class MigrationOwnerSession : IAsyncDisposable
{
    private readonly ServiceProvider _root;
    private readonly IServiceScope _scope;

    internal MigrationOwnerSession(ServiceProvider root, IServiceScope scope)
    {
        _root = root;
        _scope = scope;
    }

    /// <summary>Gets the context, which runs as the migration owner.</summary>
    public FinviaDbContext Db => _scope.ServiceProvider.GetRequiredService<FinviaDbContext>();

    /// <summary>Resolves a service from the owner scope.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The service.</returns>
    public T Get<T>()
        where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>Enters the company's scope until the handle is disposed.</summary>
    /// <param name="companyId">The company to act as.</param>
    /// <returns>The scope handle.</returns>
    public IDisposable EnterCompanyScope(Ulid companyId) => Get<CompanyScope>().Enter(companyId);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _scope.Dispose();
        await _root.DisposeAsync();
    }
}
