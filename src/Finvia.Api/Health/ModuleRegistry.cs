using Finvia.Kernel.Modules;
using Finvia.Modules.Accounting;
using Finvia.Modules.Banking;
using Finvia.Modules.DataManagement;
using Finvia.Modules.Documents;
using Finvia.Modules.Interop;
using Finvia.Modules.Inventory;
using Finvia.Modules.Manufacturing;
using Finvia.Modules.Orders;
using Finvia.Modules.Payroll;
using Finvia.Modules.Platform;
using Finvia.Modules.Reporting;
using Finvia.Modules.Security;
using Finvia.Modules.Tax;

namespace Finvia.Api.Health;

/// <summary>
/// The module composition sequence of <c>02-SYSTEM-ARCHITECTURE</c> §3.3.
/// </summary>
/// <remarks>
/// Registration is explicit and ordered: there is no dynamic plug-in discovery in v1
/// (<c>REQ-PLT-015</c>), and a module that is absent from this list cannot be reached.
/// The architecture tests assert that this list covers every module project and that the
/// composition order is a contiguous sequence starting at one.
/// </remarks>
internal static class ModuleRegistry
{
    public static IReadOnlyList<IModule> All { get; } =
    [
        new PlatformModule(),
        new SecurityModule(),
        new AccountingModule(),
        new InventoryModule(),
        new ManufacturingModule(),
        new OrdersModule(),
        new TaxModule(),
        new BankingModule(),
        new PayrollModule(),
        new ReportingModule(),
        new InteropModule(),
        new DataManagementModule(),
        new DocumentsModule(),
    ];
}
