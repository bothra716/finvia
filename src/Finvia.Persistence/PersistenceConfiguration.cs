namespace Finvia.Persistence;

/// <summary>
/// Relational provider of an installation. Both are in the approved stack
/// (<c>PROJECT-HANDOVER</c> §1.2); one authoritative store per company at any moment
/// (<c>02-SYSTEM-ARCHITECTURE</c> <c>AD-03</c>).
/// </summary>
public enum PersistenceProvider
{
    /// <summary>Single-user or offline company store.</summary>
    Sqlite,

    /// <summary>Multi-user system of record.</summary>
    PostgreSql,
}

/// <summary>
/// Provider selection for one installation.
/// </summary>
/// <remarks>
/// Physical mapping — including the money representation of
/// <c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §1 — is intentionally not implemented at M0. M0 fixes the
/// boundary; the schema and mappings arrive with the database design at M1.
/// </remarks>
public sealed record PersistenceConfiguration
{
    /// <summary>Initialises a validated configuration.</summary>
    /// <param name="provider">The selected provider.</param>
    /// <param name="dataDirectory">Absolute directory holding the company store.</param>
    /// <exception cref="ArgumentException">Thrown when the data directory is missing or relative.</exception>
    public PersistenceConfiguration(PersistenceProvider provider, string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("A data directory is required.", nameof(dataDirectory));
        }

        if (!Path.IsPathFullyQualified(dataDirectory))
        {
            throw new ArgumentException("The data directory must be an absolute path.", nameof(dataDirectory));
        }

        Provider = provider;
        DataDirectory = dataDirectory;
    }

    /// <summary>Gets the selected provider.</summary>
    public PersistenceProvider Provider { get; }

    /// <summary>Gets the absolute data directory.</summary>
    public string DataDirectory { get; }
}
