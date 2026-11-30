using Finvia.Contracts.Security;
using Finvia.Modules.Security.Authorization;
using Finvia.Modules.Security.Identity;
using Finvia.Modules.Security.Infrastructure;
using Finvia.Persistence.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.Modules.Security;

/// <summary>Composition of the Security module's services.</summary>
public static class SecurityServices
{
    /// <summary>Registers identity, roles, the authorisation evaluator and the model.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="tokenOptions">The signing material, or <see langword="null"/> for an ephemeral key.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddSecurityModule(
        this IServiceCollection services,
        AccessTokenOptions? tokenOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(tokenOptions ?? AccessTokenOptions.CreateEphemeral());
        services.AddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddSingleton<IAccessTokenService, AccessTokenService>();
        services.AddScoped<IAuthorizationPolicy, PermissionPolicy>();

        services.AddScoped<UserAccountService>();
        services.AddScoped<RoleService>();
        services.AddScoped<SessionService>();
        services.AddSingleton<IFieldMasker, FieldMasker>();

        services.AddScoped<IModelContributor, SecurityModel>();

        return services;
    }
}
