using Finvia.Kernel.Modules;

namespace Finvia.Modules.Accounting;

/// <summary>
/// Accounting Masters and Voucher Engine — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class AccountingModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("ACC"), "Accounting Masters and Voucher Engine", 3);
}
