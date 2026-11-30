using Finvia.Kernel.Modules;

namespace Finvia.Modules.Banking;

/// <summary>
/// Banking and Reconciliation — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class BankingModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("BNK"), "Banking and Reconciliation", 8);
}
