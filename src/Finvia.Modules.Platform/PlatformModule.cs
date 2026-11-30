using Finvia.Kernel.Modules;

namespace Finvia.Modules.Platform;

/// <summary>
/// Platform, Company Context and Configuration — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class PlatformModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("PLT"), "Platform, Company Context and Configuration", 1);
}
