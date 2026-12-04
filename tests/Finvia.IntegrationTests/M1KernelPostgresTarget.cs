using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Finvia.Persistence;
using Finvia.PostgresM1RecoveryFixture;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Finvia.IntegrationTests;

internal static class M1KernelPostgresTarget
{
    internal const string RunIdVariable = "FINVIA_M1_KERNEL_RUN_ID";
    internal const string ConnectionVariable = "FINVIA_M1_KERNEL_POSTGRES";
    private const string Profile = "m1-kernel-v1";
    private const int Port = 55434;

    // Test cases share the admitted batch, while each still gets its own synthetic companies.
    private static readonly Lazy<Batch> CurrentBatch = new(AdmitBatch);

    internal static Task<PlatformHarness> CreateAsync(params IInterceptor[] interceptors)
    {
        var runId = Environment.GetEnvironmentVariable(RunIdVariable);
        Skip.If(string.IsNullOrWhiteSpace(runId), "An owner-authorized disposable M1 kernel PostgreSQL run was not requested.");

        var batch = CurrentBatch.Value;
        return PlatformHarness.CreateForKernelVerificationAsync(
            PersistenceProvider.PostgreSql, batch.ConnectionString,
            [
                new M1ClusterConnectionGuard(M1ClusterBinding.ClusterName(batch.Identity.SystemIdentifier),
                    batch.Identity.Database, "finvia_app", readOnly: false, Port),
                new RuntimeConnectionGuard(batch.Identity),
                .. interceptors,
            ]);
    }

    private static Batch AdmitBatch()
    {
        var identity = new ProvisionedIdentity(
            Environment.GetEnvironmentVariable("FINVIA_M1_EXPECTED_SYSTEM_IDENTIFIER") ?? string.Empty,
            Environment.GetEnvironmentVariable("FINVIA_M1_KERNEL_DATABASE_OID") ?? string.Empty,
            Environment.GetEnvironmentVariable(RunIdVariable) ?? string.Empty);
        var target = Validate(identity, Environment.GetEnvironmentVariable(ConnectionVariable) ?? string.Empty);
        var anchor = target.RootCertificate!;
        RequirePinnedTrustAnchor(anchor, identity,
            Environment.GetEnvironmentVariable("FINVIA_M1_KERNEL_CA_SHA256") ?? string.Empty);
        ClaimBatch(Path.GetDirectoryName(anchor)!);
        return new Batch(identity, target.ConnectionString);
    }

    internal static NpgsqlConnectionStringBuilder Validate(ProvisionedIdentity identity, string connectionString)
    {
        _ = M1ClusterBinding.ClusterName(identity.SystemIdentifier);
        if (!uint.TryParse(identity.DatabaseOid, NumberStyles.None, CultureInfo.InvariantCulture, out var oid)
            || oid == 0 || oid.ToString(CultureInfo.InvariantCulture) != identity.DatabaseOid)
        {
            throw new InvalidOperationException("The independently attested M1 kernel database OID is required.");
        }

        if (!Guid.TryParseExact(identity.RunId, "N", out var id) || id == Guid.Empty || identity.RunId != id.ToString("N"))
        {
            throw new InvalidOperationException("The M1 kernel run ID must be a fresh lowercase GUID without separators.");
        }

        NpgsqlConnectionStringBuilder target;
        try
        {
            target = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("The M1 kernel PostgreSQL connection string is invalid.");
        }

        if (target.Port != Port)
        {
            throw new InvalidOperationException("M1 kernel PostgreSQL verification requires 127.0.0.1:55434.");
        }

        if (target.Host != "127.0.0.1" || target.Database != identity.Database ||
            target.Username != "finvia_app" || string.IsNullOrEmpty(target.Password) ||
            target.Pooling || target.Multiplexing ||
            target.SslMode != SslMode.VerifyFull || target.GssEncryptionMode != GssEncryptionMode.Disable ||
            string.IsNullOrWhiteSpace(target.RootCertificate) || !string.IsNullOrEmpty(target.Options)
            || !string.IsNullOrEmpty(target.SearchPath))
        {
            throw new InvalidOperationException("The PostgreSQL connection must use the disposable M1 kernel database, its private TLS CA, and the runtime role.");
        }

        return target;
    }

    internal static void RequirePinnedTrustAnchor(string path, ProvisionedIdentity identity, string expectedHash)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path) != "cluster-ca.pem"
            || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
        {
            throw new InvalidOperationException("The isolated launcher must supply the pinned PostgreSQL trust anchor.");
        }

        // The launching harness keeps the same file locked against replacement until shutdown.
        using var anchor = File.OpenRead(path);
        if (anchor.Length is < 1 or > 8192
            || Convert.ToHexStringLower(SHA256.HashData(anchor)) != expectedHash)
        {
            throw new InvalidOperationException("The PostgreSQL trust anchor differs from the isolated launcher's pin.");
        }

        M1ClusterBinding.RequireTrustAnchor(path, M1ClusterBinding.ClusterName(identity.SystemIdentifier));
    }

    internal static void ClaimBatch(string directory)
    {
        // A second test process must not reuse a prior admission, even within the same postmaster lifetime.
        using var claim = new FileStream(Path.Combine(directory, "kernel-batch.claim"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None);
    }

    internal static void RequireMarker(object? marker, ProvisionedIdentity identity)
    {
        if (marker is not string[] fields || !fields.SequenceEqual(
            [Profile, identity.SystemIdentifier, identity.Database, identity.DatabaseOid, identity.RunId],
            StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Missing or mismatched PostgreSQL M1 kernel provisioning marker.");
        }
    }

    internal sealed record ProvisionedIdentity(string SystemIdentifier, string DatabaseOid, string RunId)
    {
        internal string Database => $"finvia_m1_kernel_{RunId}";
    }

    private sealed record Batch(ProvisionedIdentity Identity, string ConnectionString);

    private sealed class RuntimeConnectionGuard(ProvisionedIdentity identity) : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            connection.Close();
            throw new InvalidOperationException("M1 kernel PostgreSQL connections require asynchronous identity verification.");
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            try
            {
                // The recovery interceptor checks TLS and endpoint on this same physical connection.
                // Only the provisioner can read pg_control_system() and issue this marker.
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT ARRAY[p.profile, p.system_identifier, p.database_name::text, p.database_oid::text,
                                 replace(p.run_id::text, '-', '')]
                    FROM finvia_m1_kernel_guard.provisioning p
                    JOIN pg_catalog.pg_database d ON d.datname = current_database() AND d.oid = p.database_oid
                    JOIN pg_catalog.pg_roles r ON r.rolname = current_user
                    JOIN pg_catalog.pg_namespace n ON n.nspname = 'finvia_m1_kernel_guard'
                    JOIN pg_catalog.pg_class marker ON marker.relnamespace = n.oid AND marker.relname = 'provisioning'
                    WHERE p.database_name = d.datname AND p.server_started_at = pg_postmaster_start_time()
                      AND (SELECT count(*) FROM finvia_m1_kernel_guard.provisioning) = 1
                      AND pg_get_userbyid(d.datdba) = 'finvia_owner'
                      AND pg_get_userbyid(n.nspowner) = 'postgres' AND pg_get_userbyid(marker.relowner) = 'postgres'
                      AND NOT EXISTS (SELECT 1 FROM aclexplode(n.nspacl) a WHERE a.grantee <> n.nspowner
                                      AND NOT (a.grantee = r.oid AND a.privilege_type = 'USAGE' AND NOT a.is_grantable))
                      AND NOT EXISTS (SELECT 1 FROM aclexplode(marker.relacl) a WHERE a.grantee <> marker.relowner
                                      AND NOT (a.grantee = r.oid AND a.privilege_type = 'SELECT' AND NOT a.is_grantable))
                      AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute WHERE attrelid = marker.oid AND attacl IS NOT NULL)
                      AND NOT (r.rolsuper OR r.rolbypassrls OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication)
                      AND NOT has_database_privilege(current_database(), 'CREATE')
                      AND NOT has_schema_privilege('public', 'CREATE')
                      AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.member = r.oid)
                      AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace s ON s.oid = c.relnamespace
                                      WHERE s.nspname = 'public' AND c.relowner = r.oid)
                    """;
                RequireMarker(await command.ExecuteScalarAsync(cancellationToken), identity);
            }
            catch
            {
                await connection.CloseAsync();
                throw;
            }
        }
    }
}
