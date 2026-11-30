using System.Reflection;
using Finvia.Kernel.Modules;

namespace Finvia.Api.Health;

/// <summary>
/// Payload returned by <c>GET /health</c>.
/// </summary>
/// <param name="Status">Liveness status; <c>ok</c> when the process is serving requests.</param>
/// <param name="Version">Informational version of the running build.</param>
/// <param name="ModuleCount">Number of modules composed into this node.</param>
/// <param name="CheckedAt">UTC time of the check.</param>
public sealed record HealthResponse(string Status, string Version, int ModuleCount, DateTimeOffset CheckedAt)
{
    /// <summary>Creates the payload for the supplied module composition.</summary>
    /// <param name="modules">The composed modules.</param>
    /// <returns>The health payload.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="modules"/> is null.</exception>
    public static HealthResponse Create(IReadOnlyList<IModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        return new HealthResponse("ok", BuildInformation.Version, modules.Count, DateTimeOffset.UtcNow);
    }
}

/// <summary>Version metadata of the running assembly.</summary>
internal static class BuildInformation
{
    public static string Version { get; } =
        typeof(BuildInformation).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";
}
