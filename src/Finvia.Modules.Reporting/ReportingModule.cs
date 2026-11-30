using Finvia.Kernel.Modules;

namespace Finvia.Modules.Reporting;

/// <summary>
/// Reporting and Drill-Down — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class ReportingModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("RPT"), "Reporting and Drill-Down", 10);
}
