using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Finvia.PostgresM1RecoveryFixture;

internal static class M1ClusterBinding
{
    internal static string ClusterName(string identifier)
    {
        if (!ulong.TryParse(identifier, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0
            || id.ToString(CultureInfo.InvariantCulture) != identifier
            || identifier is "7674901020418522016" or "7715034975659633288")
        {
            throw new InvalidOperationException("The isolated M1 cluster system identifier is invalid or protected.");
        }

        return $"finvia-m1-{identifier}";
    }

    internal static void WriteCertificates(string identifier, string dataDirectory, string rootPath)
    {
        using var serverKey = RSA.Create(3072);
        var (root, server) = CreateCertificates(ClusterName(identifier), serverKey);
        using (root)
        using (server)
        {
            WriteNew(Path.Combine(dataDirectory, "server.key"), serverKey.ExportPkcs8PrivateKeyPem());
            WriteNew(Path.Combine(dataDirectory, "server.crt"), server.ExportCertificatePem());
            WriteNew(rootPath, root.ExportCertificatePem());
        }
    }

    internal static void RequireTrustAnchor(string path, string expectedClusterName)
    {
        using var root = X509Certificate2.CreateFromPem(File.ReadAllText(path));
        if (root.GetNameInfo(X509NameType.SimpleName, forIssuer: false) != expectedClusterName
            || root.Subject != root.Issuer)
        {
            throw new InvalidOperationException("The TLS trust anchor has the wrong isolated M1 cluster identity.");
        }
    }

    internal static void TestOffline()
    {
        const string cluster = "finvia-m1-7674901020418522017";
        using var serverKey = RSA.Create(2048);
        var (root, server) = CreateCertificates(cluster, serverKey);
        var (replacementRoot, replacement) = CreateCertificates(cluster, serverKey);
        using (root)
        using (server)
        using (replacementRoot)
        using (replacement)
        using (var chain = new X509Chain())
        {
            chain.ChainPolicy.DisableCertificateDownloads = true;
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(root);
            if (!chain.Build(server) || chain.Build(replacement) || !server.MatchesHostname("127.0.0.1")
                || server.MatchesHostname("127.0.0.2"))
            {
                throw new InvalidOperationException("The TLS pin did not reject a substitute certificate or address.");
            }
        }

        M1ClusterConnectionGuard.RequireIdentity(cluster, cluster);
        try
        {
            M1ClusterConnectionGuard.RequireIdentity("finvia-m1-7674901020418522018", cluster);
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine("POSTGRES_M1_IDENTITY_OFFLINE_TESTS_PASSED");
            return;
        }

        throw new InvalidOperationException("An incorrect session identity reached the operation boundary.");
    }

    private static (X509Certificate2 Root, X509Certificate2 Server) CreateCertificates(string clusterName, RSA serverKey)
    {
        using var rootKey = RSA.Create(3072);
        var authority = new CertificateRequest($"CN={clusterName}", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        authority.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, critical: true));
        authority.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, critical: true));
        var now = DateTimeOffset.UtcNow;
        var root = authority.CreateSelfSigned(now.AddHours(-1), now.AddHours(8));
        try
        {
            var request = new CertificateRequest("CN=127.0.0.1", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
            var serial = RandomNumberGenerator.GetBytes(16);
            serial[0] = 1;
            return (root, request.Create(root, now.AddMinutes(-5), now.AddHours(4), serial));
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private static void WriteNew(string path, string pem)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file);
        writer.Write(pem);
    }
}

internal sealed class M1ClusterConnectionGuard(string clusterName, string database, string role, bool readOnly, int port = 55433)
    : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        try
        {
            using var command = IdentityQuery(connection);
            RequireIdentity(command.ExecuteScalar(), clusterName);
        }
        catch
        {
            connection.Close();
            throw;
        }
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = IdentityQuery(connection);
            RequireIdentity(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), clusterName);
        }
        catch
        {
            await connection.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static void RequireIdentity(object? result, string expectedClusterName)
    {
        if (result is not string name || name != expectedClusterName)
        {
            throw new InvalidOperationException("The opened application connection did not attest the isolated M1 cluster.");
        }
    }

    private NpgsqlCommand IdentityQuery(DbConnection connection)
    {
        if (connection is not NpgsqlConnection postgres)
        {
            throw new InvalidOperationException("Isolated M1 requires an authenticated TLS PostgreSQL connection.");
        }

        var command = postgres.CreateCommand();
        command.CommandText = """
            SELECT CASE WHEN current_database() = @database AND current_user = @role AND session_user = current_user
                AND host(inet_server_addr()) = '127.0.0.1' AND inet_server_port() = @port
                AND current_setting('server_version_num')::integer BETWEEN 180000 AND 189999
                AND current_setting('transaction_read_only') = @read_only
                AND EXISTS (SELECT 1 FROM pg_catalog.pg_stat_ssl WHERE pid = pg_backend_pid() AND ssl)
                AND EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND NOT rolsuper AND NOT rolbypassrls)
                THEN current_setting('cluster_name') END
            """;
        command.Parameters.AddWithValue("database", database);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("port", port);
        command.Parameters.AddWithValue("read_only", readOnly ? "on" : "off");
        return command;
    }
}
