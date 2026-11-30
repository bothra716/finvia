using Finvia.Kernel.Commands;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Security;
using Finvia.Kernel.Time;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>
/// The M1 probe: a command whose only effect is to prove the pipeline.
/// </summary>
/// <remarks>
/// It is deliberately inert — no table, no posting — so that what the M1 exit criteria exercise is the
/// bus itself: authorisation, idempotent replay, the audit chain, the period rule and the outbox. A
/// probe that wrote business data could pass while the pipeline was broken.
/// </remarks>
/// <param name="CommandId">The client-generated idempotency key.</param>
/// <param name="Message">An echo payload, returned so a replay can be shown to return the first result.</param>
/// <param name="PostingDate">The transaction date the period rule is evaluated against.</param>
public sealed record PingCommand(Ulid CommandId, string Message, DateOnly PostingDate) : ICommand<PingResult>
{
    /// <inheritdoc />
    public string Permission => Permissions.PlatformPing;
}

/// <summary>The probe's result, stored for replay.</summary>
/// <param name="Message">The echoed payload.</param>
/// <param name="Period">The period that covered the posting date.</param>
/// <param name="PostingDate">The transaction date.</param>
/// <param name="AppliedAt">The instant the command was applied.</param>
public sealed record PingResult(string Message, string Period, DateOnly PostingDate, DateTimeOffset AppliedAt);

/// <summary>Applies <see cref="PingCommand"/>.</summary>
public sealed class PingCommandHandler : CommandHandler<PingCommand, PingResult>
{
    private readonly PeriodService _periods;
    private readonly IClock _clock;

    /// <summary>Initialises the handler.</summary>
    /// <param name="periods">The period service that enforces the posting rule.</param>
    /// <param name="clock">The clock.</param>
    public PingCommandHandler(PeriodService periods, IClock clock)
    {
        _periods = periods;
        _clock = clock;
    }

    /// <inheritdoc />
    protected override async Task<PingResult> HandleAsync(
        PingCommand command,
        CommandContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        var period = await _periods.EnsurePostableAsync(command.PostingDate, cancellationToken).ConfigureAwait(false);

        return new PingResult(command.Message, period.PeriodName, command.PostingDate, _clock.UtcNow);
    }
}
