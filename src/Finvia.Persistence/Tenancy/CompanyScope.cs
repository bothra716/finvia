using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

    /// <summary>
    /// Enters a company scope and opens a database transaction with transaction-local PostgreSQL RLS
    /// context (<c>app.company_id</c>, <c>is_local = true</c>) so pooled connections never retain a
    /// tenant context after the transaction ends.
    /// </summary>
    /// <param name="db">The database context.</param>
    /// <param name="companyId">The authenticated company to scope to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A transaction scope handle that commits or rolls back and restores the prior scope.</returns>
    public Task<CompanyTransaction> EnterTransactionAsync(
        DbContext db,
        Ulid companyId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        // Enter synchronously in the caller's ExecutionContext so AsyncLocal<Ulid?> flows back to the caller.
        var scopeHandle = Enter(companyId);
        return BeginTransactionInternalAsync(db, companyId, scopeHandle, cancellationToken);
    }

    private static async Task<CompanyTransaction> BeginTransactionInternalAsync(
        DbContext db,
        Ulid companyId,
        IDisposable scopeHandle,
        CancellationToken cancellationToken)
    {
        try
        {
            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (db.Database.IsNpgsql())
                {
                    await db.Database
                        .ExecuteSqlAsync($"SELECT set_config('app.company_id', {companyId.Value}, true)", cancellationToken)
                        .ConfigureAwait(false);
                }

                return new CompanyTransaction(scopeHandle, transaction);
            }
            catch
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            scopeHandle.Dispose();
            throw;
        }
    }

    /// <summary>A company-scoped database transaction that clears RLS context on completion.</summary>
    public sealed class CompanyTransaction : IAsyncDisposable
    {
        private readonly IDisposable _scopeHandle;
        private readonly IDbContextTransaction _transaction;
        private bool _completed;
        private bool _disposed;

        internal CompanyTransaction(IDisposable scopeHandle, IDbContextTransaction transaction)
        {
            _scopeHandle = scopeHandle;
            _transaction = transaction;
        }

        /// <summary>Commits the transaction.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (_completed)
            {
                return;
            }

            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _completed = true;
        }

        /// <summary>Rolls back the transaction.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        public async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (_completed)
            {
                return;
            }

            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            _completed = true;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                await _transaction.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _scopeHandle.Dispose();
            }
        }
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
