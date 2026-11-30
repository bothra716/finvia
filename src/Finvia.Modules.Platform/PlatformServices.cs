using Finvia.Kernel.Commands;
using Finvia.Kernel.Time;
using Finvia.Modules.Platform.Infrastructure;
using Finvia.Persistence.Model;
using Microsoft.Extensions.DependencyInjection;

namespace Finvia.Modules.Platform;

/// <summary>Composition of the Platform module's services.</summary>
public static class PlatformServices
{
    /// <summary>Registers the command bus, audit, outbox, sequences, periods and parameters.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddPlatformModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IClock>(SystemClock.Instance);

        services.AddScoped<AuditTrail>();
        services.AddScoped<SequenceAllocator>();
        services.AddScoped<OutboxWriter>();
        services.AddScoped<OutboxDispatcher>();
        services.AddScoped<CompanyService>();
        services.AddScoped<PeriodService>();
        services.AddScoped<StatutoryParameterStore>();

        services.AddScoped<ICommandBus, CommandBus>();
        services.AddScoped<ICommandHandler, PingCommandHandler>();

        services.AddScoped<IModelContributor, CompanyModel>();
        services.AddScoped<IModelContributor, PlatformModel>();

        return services;
    }
}
