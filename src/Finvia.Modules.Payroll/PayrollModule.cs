using Finvia.Kernel.Modules;

namespace Finvia.Modules.Payroll;

/// <summary>
/// Payroll and Human Resources — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class PayrollModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("PAY"), "Payroll and Human Resources", 9);
}
