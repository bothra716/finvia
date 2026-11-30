using Finvia.Kernel.Modules;

namespace Finvia.Modules.Security;

/// <summary>
/// Security, Access and Encryption — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class SecurityModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("SEC"), "Security, Access and Encryption", 2);
}
