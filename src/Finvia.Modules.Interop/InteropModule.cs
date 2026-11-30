using Finvia.Kernel.Modules;

namespace Finvia.Modules.Interop;

/// <summary>
/// Interoperability — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class InteropModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("IOX"), "Interoperability", 11);
}
