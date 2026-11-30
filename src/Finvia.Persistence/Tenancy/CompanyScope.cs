using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;

namespace Finvia.Persistence.Tenancy;

/// <summary>
/// An entity that belongs to exactly one company (<c>06-SECURITY-SYNC-INTEGRATIONS</c> §3.1 layer 3).
/// </summary>
/// <remarks>
/// The column is mandatory and carries no default: a scope is never invented, and a row without one
/// cannot be stored.
/// </remarks>
public interface ICompanyOwned
{
    /// <summary>Gets or sets the owning company.</summary>
    Ulid CompanyId { get; set; }
}

/// <summary>
/// An entity that must never be updated or deleted once written (the audit trail, <c>06</c> §5.3).
/// </summary>
public interface IAppendOnly
{
}

/// <summary>
/// The company scope in force for the current unit of work.
/// </summary>
/// <remarks>
/// <para>
/// Layer 1 of isolation: the scope is fixed from the token, and every query filter and stamped insert
/// reads it. There is no API to run a query "for all companies" — the audited consolidation façade is
/// a separate, later surface.
/// </para>
/// <para>
/// An unset scope is a refusal, not a wildcard: a query without a company throws
/// (<see cref="FinviaErrorCodes.CompanyScopeRequired"/>) instead of returning every company's rows.
/// </para>
/// </remarks>
public sealed class CompanyScope
{
    private readonly AsyncLocal<Ulid?> _current = new();

    /// <summary>Gets the scope, or <see langword="null"/> when none is set.</summary>
    public Ulid? CompanyId => _current.Value;

    /// <summary>Gets the scope, refusing to proceed when none is set.</summary>
    /// <exception cref="FinviaDomainException">Thrown when no company scope is set.</exception>
    public Ulid RequiredCompanyId =>
        _current.Value ?? throw new FinviaDomainException(
            FinviaErrorCodes.CompanyScopeRequired,
            "No company scope is set for this unit of work.");

    /// <summary>Enters a scope until the returned handle is disposed.</summary>
    /// <param name="companyId">The company to scope to.</param>
    /// <returns>A handle that restores the previous scope.</returns>
    /// <exception cref="FinviaDomainException">Thrown when the company is empty.</exception>
    public IDisposable Enter(Ulid companyId)
    {
        if (companyId.IsEmpty)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.CompanyScopeRequired,
                "A company scope cannot be empty.");
        }

        var previous = _current.Value;
        _current.Value = companyId;
        return new ScopeHandle(this, previous);
    }

    private sealed class ScopeHandle : IDisposable
    {
        private readonly CompanyScope _scope;
        private readonly Ulid? _previous;
        private bool _disposed;

        public ScopeHandle(CompanyScope scope, Ulid? previous)
        {
            _scope = scope;
            _previous = previous;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _scope._current.Value = _previous;
        }
    }
}
