namespace Finvia.Kernel.Security;

/// <summary>
/// The permission vocabulary: <c>resource.action</c> strings (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §2.1).
/// </summary>
/// <remarks>
/// Permissions are declared here as constants so a typo is a compile error rather than a silent denial
/// or, worse, a silent grant. Authorisation is deny-by-default: a permission that is not listed in the
/// resolved set is refused (<c>06</c> §2.5).
/// </remarks>
public static class Permissions
{
    /// <summary>Applies the synthetic M1 probe command.</summary>
    public const string PlatformPing = "platform.ping";

    /// <summary>Manages company master data and fiscal setup.</summary>
    public const string AdminCompanyManage = "admin.company.manage";

    /// <summary>Opens, closes and locks a company period.</summary>
    public const string AdminPeriodManage = "admin.period.manage";

    /// <summary>Activates a verified statutory parameter for a company (<c>08</c> §7.4).</summary>
    public const string TaxParameterActivate = "tax.parameter.activate";

    /// <summary>Reads the audit trail.</summary>
    public const string ReportAuditView = "report.audit.view";

    /// <summary>Manages users, roles and permission sets.</summary>
    public const string AdminUserManage = "admin.user.manage";

    /// <summary>Gets every declared permission, for the owner role and for fixtures.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        PlatformPing,
        AdminCompanyManage,
        AdminPeriodManage,
        TaxParameterActivate,
        ReportAuditView,
        AdminUserManage,
    ];
}
