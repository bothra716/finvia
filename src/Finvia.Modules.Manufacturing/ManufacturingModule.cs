using Finvia.Kernel.Modules;

namespace Finvia.Modules.Manufacturing;

/// <summary>
/// Manufacturing and Job Work — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class ManufacturingModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("MFG"), "Manufacturing and Job Work", 5);
}
