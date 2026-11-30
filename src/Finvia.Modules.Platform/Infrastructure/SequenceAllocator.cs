using Finvia.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>
/// Hands out server-side monotonic numbers: outbox order, document numbers and audit positions.
/// </summary>
/// <remarks>
/// A sequence is server-assigned and never authored by a client (<c>08</c> §5.4). On PostgreSQL the
/// row is locked with <c>FOR UPDATE</c> so two concurrent commands cannot take the same number; on
/// SQLite the command's transaction already serialises writers.
/// </remarks>
public sealed class SequenceAllocator
{
    private readonly FinviaDbContext _db;

    /// <summary>Initialises the allocator.</summary>
    /// <param name="db">The command's context.</param>
    public SequenceAllocator(FinviaDbContext db) => _db = db;

    /// <summary>Allocates the next value of a named counter for the scoped company.</summary>
    /// <param name="name">The counter name, for example <c>plt_outbox</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The allocated value; numbering starts at one.</returns>
    public async Task<long> NextAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var companyId = _db.CurrentCompanyId;
        CompanySequence? sequence;

        if (_db.Database.IsNpgsql())
        {
            var locked = await _db
                .Set<CompanySequence>()
                .FromSql($"SELECT * FROM plt_sequence WHERE company_id = {companyId.Value} AND name = {name} FOR UPDATE")
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            sequence = locked.SingleOrDefault();
        }
        else
        {
            sequence = await _db
                .Set<CompanySequence>()
                .SingleOrDefaultAsync(row => row.Name == name, cancellationToken)
                .ConfigureAwait(false);
        }

        if (sequence is null)
        {
            sequence = new CompanySequence { CompanyId = companyId, Name = name, NextValue = 1 };
            _db.Add(sequence);
        }

        var allocated = sequence.NextValue;
        sequence.NextValue = checked(allocated + 1);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return allocated;
    }
}
