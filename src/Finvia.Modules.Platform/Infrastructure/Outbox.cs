using System.Text.Json;
using Finvia.Contracts.Outbox;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>
/// Writes domain events inside the command's transaction (<c>AD-06</c>).
/// </summary>
public sealed class OutboxWriter
{
    private readonly FinviaDbContext _db;
    private readonly SequenceAllocator _sequences;
    private readonly IClock _clock;

    /// <summary>Initialises the writer.</summary>
    /// <param name="db">The command's context.</param>
    /// <param name="sequences">The per-company counter allocator.</param>
    /// <param name="clock">The clock that timestamps events.</param>
    public OutboxWriter(FinviaDbContext db, SequenceAllocator sequences, IClock clock)
    {
        _db = db;
        _sequences = sequences;
        _clock = clock;
    }

    /// <summary>Enqueues an event in the ambient transaction.</summary>
    /// <param name="commandId">The command that raised it.</param>
    /// <param name="eventType">The event type.</param>
    /// <param name="payload">The payload, serialised as JSON.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored event.</returns>
    public async Task<OutboxEvent> EnqueueAsync(
        Ulid commandId,
        string eventType,
        object payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentNullException.ThrowIfNull(payload);

        var sequence = await _sequences.NextAsync("plt_outbox", cancellationToken).ConfigureAwait(false);

        var stored = new OutboxEvent
        {
            CompanyId = _db.CurrentCompanyId,
            OutboxId = Ulid.New(),
            Seq = sequence,
            CommandId = commandId,
            EventType = eventType,
            PayloadJson = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            OccurredAt = _clock.UtcNow,
        };

        _db.Add(stored);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return stored;
    }
}

/// <summary>
/// Delivers stored events to their consumers, after the command has committed (<c>02</c> §7.3).
/// </summary>
/// <remarks>
/// Delivery is at-least-once and every consumer deduplicates by event id. An event is marked processed
/// only after its handler returns, so a crash between the two delivers it again rather than losing it.
/// </remarks>
public sealed class OutboxDispatcher
{
    private readonly FinviaDbContext _db;
    private readonly IReadOnlyList<IOutboxHandler> _handlers;
    private readonly CompanyScope _scope;
    private readonly IClock _clock;

    /// <summary>Initialises the dispatcher.</summary>
    /// <param name="db">The context to dispatch with.</param>
    /// <param name="handlers">The registered consumers.</param>
    /// <param name="scope">The company scope accessor.</param>
    /// <param name="clock">The clock that stamps completion.</param>
    public OutboxDispatcher(
        FinviaDbContext db,
        IEnumerable<IOutboxHandler> handlers,
        CompanyScope scope,
        IClock clock)
    {
        _db = db;
        _handlers = handlers.ToList();
        _scope = scope;
        _clock = clock;
    }

    /// <summary>Dispatches every pending event of one company, in sequence order.</summary>
    /// <param name="companyId">The company whose events to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of events dispatched.</returns>
    public async Task<int> DispatchPendingAsync(Ulid companyId, CancellationToken cancellationToken = default)
    {
        if (companyId.IsEmpty)
        {
            return 0;
        }

        using var scope = _scope.Enter(companyId);

        var pending = await _db
            .Set<OutboxEvent>()
            .Where(entry => entry.ProcessedAt == null)
            .OrderBy(entry => entry.Seq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var entry in pending)
        {
            var envelope = new OutboxEnvelope(
                entry.OutboxId,
                entry.CompanyId,
                entry.CommandId,
                entry.EventType,
                entry.PayloadJson,
                entry.OccurredAt);

            foreach (var handler in _handlers.Where(handler => handler.EventType == entry.EventType))
            {
                await handler.HandleAsync(envelope, cancellationToken).ConfigureAwait(false);
            }

            entry.Attempts++;
            entry.ProcessedAt = _clock.UtcNow;
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return pending.Count;
    }
}
