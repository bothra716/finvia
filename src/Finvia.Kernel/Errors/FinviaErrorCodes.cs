namespace Finvia.Kernel.Errors;

/// <summary>
/// Stable, machine-readable error codes.
/// </summary>
/// <remarks>
/// A code is part of the contract: clients branch on it, tests assert it, and an audit entry records
/// it. Codes are never renumbered, and a new condition gets a new code rather than a reworded message.
/// </remarks>
public static class FinviaErrorCodes
{
    /// <summary>A money value is outside the portable domain (<c>08</c> §1.4).</summary>
    public const string MoneyOutOfRange = "MONEY_OUT_OF_RANGE";

    /// <summary>A quantity is outside the portable domain.</summary>
    public const string QuantityOutOfRange = "QUANTITY_OUT_OF_RANGE";

    /// <summary>A rate is outside the portable domain.</summary>
    public const string RateOutOfRange = "RATE_OUT_OF_RANGE";

    /// <summary>An exchange rate is outside the portable domain.</summary>
    public const string FxRateOutOfRange = "FX_RATE_OUT_OF_RANGE";

    /// <summary>The actor does not hold the permission the command requires (<c>AC-SEC-01</c>).</summary>
    public const string PermissionDenied = "PERMISSION_DENIED";

    /// <summary>A command arrived without a resolved company scope, so it is refused.</summary>
    public const string CompanyScopeRequired = "COMPANY_SCOPE_REQUIRED";

    /// <summary>A command was addressed to a company other than the resolved scope.</summary>
    public const string CompanyMismatch = "COMPANY_MISMATCH";

    /// <summary>Posting into a closed or locked period is refused (<c>REQ-PLT-002</c>).</summary>
    public const string PeriodLocked = "PERIOD_LOCKED";

    /// <summary>The company is shut and cannot be posted to.</summary>
    public const string CompanyInactive = "COMPANY_INACTIVE";

    /// <summary>No period covers the transaction date.</summary>
    public const string PeriodNotFound = "PERIOD_NOT_FOUND";

    /// <summary>A period's end precedes its start.</summary>
    public const string PeriodRangeInvalid = "PERIOD_RANGE_INVALID";

    /// <summary>The same command id is already being applied by another request.</summary>
    public const string CommandInProgress = "COMMAND_IN_PROGRESS";

    /// <summary>The audit chain's stored head does not match a recomputation of the chain.</summary>
    public const string AuditChainBroken = "AUDIT_CHAIN_BROKEN";

    /// <summary>An append-only row was updated or deleted; the audit trail is immutable (<c>06</c> §5.3).</summary>
    public const string AppendOnlyViolation = "APPEND_ONLY_VIOLATION";

    /// <summary>A command's idempotency record exists but has not completed.</summary>
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";

    /// <summary>No signed verification record exists for the parameter's statutory domain (<c>08</c> §7.4).</summary>
    public const string StatutoryDomainNotVerified = "STATUTORY_DOMAIN_NOT_VERIFIED";

    /// <summary>A controlling <c>L-</c> item is still open (<c>05</c> §7).</summary>
    public const string StatutoryLItemOpen = "STATUTORY_L_ITEM_OPEN";

    /// <summary>The parameter carries no primary citation with an effective range.</summary>
    public const string StatutoryParameterNotCited = "STATUTORY_PARAMETER_NOT_CITED";

    /// <summary>The parameter's draft fixture has not been promoted.</summary>
    public const string StatutoryFixtureNotPromoted = "STATUTORY_FIXTURE_NOT_PROMOTED";

    /// <summary>The parameter's effective range has ended and has no successor.</summary>
    public const string StatutoryParameterExpired = "STATUTORY_PARAMETER_EXPIRED";

    /// <summary>Two active rows overlap for the same key and date.</summary>
    public const string StatutoryParameterConflict = "STATUTORY_PARAMETER_CONFLICT";

    /// <summary>No parameter resolves for the transaction date; there is no fallback (<c>SR-3</c>).</summary>
    public const string StatutoryParameterUnresolved = "STATUTORY_PARAMETER_UNRESOLVED";

    /// <summary>No parameter row with this key exists for the company.</summary>
    public const string StatutoryParameterNotFound = "STATUTORY_PARAMETER_NOT_FOUND";

    /// <summary>A parameter carries both a rate and an amount, or neither.</summary>
    public const string StatutoryParameterValueInvalid = "STATUTORY_PARAMETER_VALUE_INVALID";

    /// <summary>A parameter's effective range ends before it starts.</summary>
    public const string StatutoryParameterRangeInvalid = "STATUTORY_PARAMETER_RANGE_INVALID";

    /// <summary>The username or password is wrong.</summary>
    public const string InvalidCredentials = "AUTH_INVALID_CREDENTIALS";

    /// <summary>The account is locked after repeated failures.</summary>
    public const string AccountLockedOut = "AUTH_ACCOUNT_LOCKED";

    /// <summary>The account is disabled.</summary>
    public const string AccountInactive = "AUTH_ACCOUNT_INACTIVE";

    /// <summary>The session is unknown, expired or revoked.</summary>
    public const string SessionInvalid = "AUTH_SESSION_INVALID";

    /// <summary>The session is bound to another device (<c>06</c> §1.3).</summary>
    public const string SessionDeviceMismatch = "AUTH_SESSION_DEVICE_MISMATCH";

    /// <summary>A company code, username or role name is already taken within its scope.</summary>
    public const string DuplicateKey = "DUPLICATE_KEY";

    /// <summary>An entity named by the command does not exist in the resolved scope.</summary>
    public const string NotFound = "NOT_FOUND";
}
