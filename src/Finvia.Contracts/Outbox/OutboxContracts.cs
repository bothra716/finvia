using Finvia.Kernel.Primitives;

namespace Finvia.Contracts.Outbox;

/// <summary>One dispatched domain event.</summary>
/// <param name="EventId">The consumer's idempotency key.</param>
/// <param name="CompanyId">The company the event belongs to.</param>
/// <param name="CommandId">The command that raised it.</param>
/// <param name="EventType">The event type, for example <c>CommandApplied</c>.</param>
/// <param name="PayloadJson">The payload as JSON.</param>
/// <param name="OccurredAt">The instant the event was raised, in UTC.</param>
public sealed record OutboxEnvelope(
    Ulid EventId,
    Ulid CompanyId,
    Ulid CommandId,
    string EventType,
    string PayloadJson,
    DateTimeOffset OccurredAt);

/// <summary>
/// A consumer of one event type.
/// </summary>
/// <remarks>
/// Delivery is at-least-once (<c>AD-06</c>): a handler must be idempotent by
/// <see cref="OutboxEnvelope.EventId"/> and must not assume it runs inside the command's transaction.
/// </remarks>
public interface IOutboxHandler
{
    /// <summary>Gets the event type this handler consumes.</summary>
    string EventType { get; }

    /// <summary>Handles one event.</summary>
    /// <param name="envelope">The event.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the event is fully applied.</returns>
    Task HandleAsync(OutboxEnvelope envelope, CancellationToken cancellationToken);
}
