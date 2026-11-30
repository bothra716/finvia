using Finvia.Kernel.Modules;

namespace Finvia.Modules.Orders;

/// <summary>
/// Order Processing — module registry entry (02-SYSTEM-ARCHITECTURE §2.1).
/// M0 registers identity and composition order only: no domain behaviour is
/// implemented at this milestone, by design.
/// </summary>
public sealed class OrdersModule : IModule
{
    /// <inheritdoc />
    public ModuleDescriptor Descriptor { get; } =
        new(ModuleId.Create("ORD"), "Order Processing", 6);
}
