using Finvia.Kernel.Modules;

namespace Finvia.Modules.Documents;

/// <summary>
/// Documents, Printing and Dispatch — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class DocumentsModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("DOC"), "Documents, Printing and Dispatch", 13);
}
