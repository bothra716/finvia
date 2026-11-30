using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;

namespace Finvia.Kernel.Commands;

/// <summary>
/// A mutation request. Every mutation from every client is a command
/// (<c>02-SYSTEM-ARCHITECTURE</c> §7.1); there is no second path, including imports.
/// </summary>
public interface ICommand
{
    /// <summary>Gets the client-generated idempotency key (a ULID, <c>08</c> §5.4).</summary>
    Ulid CommandId { get; }

    /// <summary>Gets the permission the actor must hold for this command to be accepted.</summary>
    string Permission { get; }
}

/// <summary>A command that produces a result.</summary>
/// <typeparam name="TResult">The result returned to the caller and stored for replay.</typeparam>
public interface ICommand<TResult> : ICommand
{
}

/// <summary>
/// Handles one command inside the command's transaction.
/// </summary>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
/// <remarks>
/// A handler performs domain work and may write audit deltas and outbox events through the context it
/// is given. It does not open a transaction, commit, or dispatch events: the bus owns all three.
/// </remarks>
public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    /// <summary>Applies the command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="context">The resolved company, actor and permissions.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    Task<TResult> HandleAsync(TCommand command, CommandContext context, CancellationToken cancellationToken);
}

/// <summary>
/// A handler addressable without generics, so the bus can dispatch on a command's runtime type.
/// </summary>
public interface ICommandHandler
{
    /// <summary>Gets the command type this handler accepts.</summary>
    Type CommandType { get; }

    /// <summary>Applies the command and returns its result boxed.</summary>
    /// <param name="command">The command.</param>
    /// <param name="context">The resolved scope.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The boxed result.</returns>
    Task<object?> HandleAsync(object command, CommandContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Base class for a typed handler, binding it to the non-generic dispatch surface.
/// </summary>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
public abstract class CommandHandler<TCommand, TResult> : ICommandHandler
    where TCommand : ICommand<TResult>
{
    /// <inheritdoc />
    public Type CommandType => typeof(TCommand);

    /// <inheritdoc />
    async Task<object?> ICommandHandler.HandleAsync(object command, CommandContext context, CancellationToken cancellationToken) =>
        await HandleAsync((TCommand)command, context, cancellationToken).ConfigureAwait(false);

    /// <summary>Applies the command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="context">The resolved scope.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    protected abstract Task<TResult> HandleAsync(TCommand command, CommandContext context, CancellationToken cancellationToken);
}

/// <summary>
/// The resolved scope of one command: who is acting, for which company, holding which permissions.
/// </summary>
/// <remarks>
/// The scope is resolved from the token and never from the request body
/// (<c>08-ARCHITECTURE-DECISIONS-ADDENDUM</c> §2.3). A command cannot carry its own company.
/// </remarks>
public sealed class CommandContext
{
    /// <summary>Initialises the scope.</summary>
    /// <param name="companyId">The company the actor is acting for.</param>
    /// <param name="actorUserId">The authenticated user.</param>
    /// <param name="permissions">The permission set in force for this session.</param>
    /// <param name="deviceId">The bound device, when the session carries one.</param>
    /// <exception cref="FinviaDomainException">Thrown when the company or actor is missing.</exception>
    public CommandContext(Ulid companyId, Ulid actorUserId, IReadOnlySet<string> permissions, Ulid? deviceId = null)
    {
        if (companyId.IsEmpty)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.CompanyScopeRequired,
                "A command requires a resolved company scope.");
        }

        if (actorUserId.IsEmpty)
        {
            throw new FinviaDomainException(
                FinviaErrorCodes.CompanyScopeRequired,
                "A command requires an authenticated actor.");
        }

        CompanyId = companyId;
        ActorUserId = actorUserId;
        Permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        DeviceId = deviceId;
    }

    /// <summary>Gets the company the actor is acting for.</summary>
    public Ulid CompanyId { get; }

    /// <summary>Gets the authenticated user.</summary>
    public Ulid ActorUserId { get; }

    /// <summary>Gets the permission set in force.</summary>
    public IReadOnlySet<string> Permissions { get; }

    /// <summary>Gets the bound device identifier, when the session carries one.</summary>
    public Ulid? DeviceId { get; }
}

/// <summary>The outcome of a command, including whether it was a replay.</summary>
/// <typeparam name="TResult">The result type.</typeparam>
/// <param name="Result">The result, either freshly produced or replayed from the idempotency record.</param>
/// <param name="Replayed"><see langword="true"/> when the command had already been applied.</param>
public sealed record CommandOutcome<TResult>(TResult Result, bool Replayed);

/// <summary>
/// The single entry point for every mutation.
/// </summary>
public interface ICommandBus
{
    /// <summary>Applies a command, or returns the stored outcome of an identical earlier one.</summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="command">The command, carrying its own idempotency key.</param>
    /// <param name="context">The resolved scope.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The outcome and whether it was replayed.</returns>
    Task<CommandOutcome<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CommandContext context,
        CancellationToken cancellationToken = default);
}
