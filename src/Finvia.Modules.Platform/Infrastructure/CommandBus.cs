using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finvia.Contracts.Security;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Integrity;
using Finvia.Kernel.Primitives;
using Finvia.Kernel.Time;
using Finvia.Persistence;
using Finvia.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Finvia.Modules.Platform.Infrastructure;

/// <summary>
/// The single path every mutation takes (<c>02-SYSTEM-ARCHITECTURE</c> §7.1, <c>AD-05</c>).
/// </summary>
/// <remarks>
/// <para>
/// One transaction per command, spanning every module it touches. Audit, outbox and the idempotency
/// record are written inside it, so a rolled-back command leaves no trace of a partial change and a
/// committed one cannot lack its audit entry.
/// </para>
/// <para>
/// Ordering note: authorisation runs before the idempotency lookup. <c>02</c> §7.1 lists the lookup
/// first, but returning a stored result to an actor who could not have issued the command would leak
/// data across a permission change, and <c>06</c> §2.5 makes deny-by-default precede every data
/// access. The observable behaviour for a lawful caller is identical.
/// </para>
/// </remarks>
public sealed class CommandBus : ICommandBus
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    private readonly FinviaDbContext _db;
    private readonly Dictionary<Type, ICommandHandler> _handlers;
    private readonly IAuthorizationPolicy _policy;
    private readonly CompanyScope _scope;
    private readonly AuditTrail _audit;
    private readonly OutboxWriter _outbox;
    private readonly IClock _clock;

    /// <summary>Initialises the bus.</summary>
    /// <param name="db">The context of the command.</param>
    /// <param name="handlers">The registered command handlers.</param>
    /// <param name="policy">The single authorisation evaluator.</param>
    /// <param name="scope">The company scope accessor.</param>
    /// <param name="audit">The audit trail writer.</param>
    /// <param name="outbox">The outbox writer.</param>
    /// <param name="clock">The clock.</param>
    /// <exception cref="InvalidOperationException">Thrown when two handlers claim one command type.</exception>
    public CommandBus(
        FinviaDbContext db,
        IEnumerable<ICommandHandler> handlers,
        IAuthorizationPolicy policy,
        CompanyScope scope,
        AuditTrail audit,
        OutboxWriter outbox,
        IClock clock)
    {
        _db = db;
        _policy = policy;
        _scope = scope;
        _audit = audit;
        _outbox = outbox;
        _clock = clock;
        _handlers = handlers
            .GroupBy(handler => handler.CommandType)
            .ToDictionary(group => group.Key, group => group.Count() == 1
                ? group.Single()
                : throw new InvalidOperationException(
                    $"More than one handler claims {group.Key.Name}."));
    }

    /// <inheritdoc />
    public async Task<CommandOutcome<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CommandContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        if (command.CommandId.IsEmpty)
        {
            throw new ArgumentException("A command requires a client-generated command id.", nameof(command));
        }

        using var companyScope = _scope.Enter(context.CompanyId);

        if (!_handlers.TryGetValue(command.GetType(), out var handler))
        {
            throw new InvalidOperationException($"No handler is registered for {command.GetType().Name}.");
        }

        // One transaction covers the company context, the denial audit, the replay lookup and the
        // command itself. The order is not cosmetic: on PostgreSQL app.company_id is a transaction-local
        // setting read by every row policy, so a replay lookup outside this transaction would read past
        // row-level security, miss the stored result and re-apply the command.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (_db.Database.IsNpgsql())
        {
            // set_config(..., is_local: true) is the parameterisable form of SET LOCAL; PostgreSQL does
            // not accept a bind parameter in a SET statement. It is transaction-scoped, so a pooled
            // connection carries no company context once this command's transaction ends.
            await _db.Database
                .ExecuteSqlAsync($"SELECT set_config('app.company_id', {context.CompanyId.Value}, true)", cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            _policy.Demand(context, command.Permission);
        }
        catch (FinviaDomainException denial) when (denial.Code == FinviaErrorCodes.PermissionDenied)
        {
            // A denial is audited: privilege probing must be visible (`AC-SEC-08`). The audit entry is
            // committed only if it was written; a rolled-back one must not turn the denial into an allow.
            var audited = await RecordDenialAsync(command, context, cancellationToken).ConfigureAwait(false);

            if (audited)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            throw;
        }

        var requestHash = ComputeRequestHash(command);
        var replay = await TryReplayAsync(command, context, requestHash, cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return replay;
        }

        var record = new CommandIdempotency
        {
            CompanyId = context.CompanyId,
            CommandId = command.CommandId,
            CommandType = command.GetType().Name,
            ActorUserId = context.ActorUserId,
            RequestHash = requestHash,
            Status = "in_progress",
            CreatedAt = _clock.UtcNow,
            ExpiresAt = _clock.UtcNow.AddHours(72),
        };

        _db.Add(record);

        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new FinviaDomainException(
                FinviaErrorCodes.IdempotencyConflict,
                $"{command.CommandId} is already being applied.",
                exception);
        }

        var raw = await handler.HandleAsync(command, context, cancellationToken).ConfigureAwait(false);
        var result = raw is null ? default! : (TResult)raw;

        await _audit
            .AppendAsync(
                context,
                command.CommandId,
                command.GetType().Name,
                command.CommandId.Value,
                "CREATE",
                JsonSerializer.Serialize(new { permission = command.Permission, result }, Json),
                correlationId: command.CommandId.Value,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await _outbox
            .EnqueueAsync(command.CommandId, "CommandApplied", new { command = command.GetType().Name, result }, cancellationToken)
            .ConfigureAwait(false);

        record.Status = "completed";
        record.ResultJson = JsonSerializer.Serialize(result, Json);
        record.CompletedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CommandOutcome<TResult>(result, false);
    }

    private async Task<bool> RecordDenialAsync(ICommand command, CommandContext context, CancellationToken cancellationToken)
    {
        try
        {
            await _audit
                .AppendAsync(
                    context,
                    command.CommandId,
                    command.GetType().Name,
                    command.CommandId.Value,
                    "DENY",
                    JsonSerializer.Serialize(new { permission = command.Permission }, Json),
                    correlationId: command.CommandId.Value,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return true;
        }
        catch (DbUpdateException)
        {
            // The denial itself is the security outcome; an audit failure must not turn it into an
            // allow. The caller rolls back instead of committing a half-written denial.
            return false;
        }
    }

    private async Task<CommandOutcome<TResult>?> TryReplayAsync<TResult>(
        ICommand<TResult> command,
        CommandContext context,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var commandType = command.GetType().Name;
        var existing = await _db
            .Set<CommandIdempotency>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                record => record.CompanyId == context.CompanyId && record.CommandId == command.CommandId,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return null;
        }

        if (existing.CompanyId != context.CompanyId
            || !string.Equals(existing.CommandType, commandType, StringComparison.Ordinal)
            || existing.ActorUserId != context.ActorUserId
            || existing.CommandId != command.CommandId
            || string.IsNullOrEmpty(existing.RequestHash)
            || !HashesEqual(existing.RequestHash, requestHash))
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.IdempotencyConflict,
                $"{command.CommandId} is already bound to another command, actor, company or request payload.");
        }

        if (existing.Status != "completed" || existing.ResultJson is null)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.IdempotencyConflict,
                $"{command.CommandId} is recorded but has not completed; retry after it settles.");
        }

        var replayed = JsonSerializer.Deserialize<TResult>(existing.ResultJson, Json);
        return new CommandOutcome<TResult>(replayed!, true);
    }

    private static string ComputeRequestHash(ICommand command) =>
        Hashing.Sha256Hex(JsonSerializer.Serialize(command, command.GetType(), Json));

    private static bool HashesEqual(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
}
