using Finvia.Contracts.Security;
using Finvia.Kernel.Commands;
using Finvia.Kernel.Errors;
using Finvia.Kernel.Primitives;
using Finvia.Modules.Platform.Infrastructure;

namespace Finvia.Api.Endpoints;

/// <summary>A probe request.</summary>
/// <param name="CommandId">The client-generated idempotency key.</param>
/// <param name="Message">An echo payload.</param>
/// <param name="PostingDate">The transaction date, as <c>yyyy-MM-dd</c>.</param>
public sealed record PingRequest(string CommandId, string Message, string PostingDate);

/// <summary>A probe response.</summary>
/// <param name="Replayed">Whether this call returned a previously stored result.</param>
/// <param name="Message">The echoed payload.</param>
/// <param name="Period">The period that covered the posting date.</param>
/// <param name="AppliedAt">When the command was first applied.</param>
public sealed record PingResponse(bool Replayed, string Message, string Period, DateTimeOffset AppliedAt);

/// <summary>The probe endpoint: the whole command pipeline over HTTP.</summary>
public static class PingEndpoints
{
    /// <summary>Maps the probe endpoint.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application, for chaining.</returns>
    public static WebApplication MapPingEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/ping", async (
            HttpRequest http,
            PingRequest request,
            IAccessTokenService tokens,
            ICommandBus bus,
            CancellationToken cancellationToken) =>
        {
            var header = http.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                !tokens.TryValidate(header["Bearer ".Length..], out var context) ||
                context is null)
            {
                return Results.Unauthorized();
            }

            if (!Ulid.TryParse(request.CommandId, out var commandId))
            {
                return Results.BadRequest(new { code = "INVALID_COMMAND_ID", message = "Command id is not a ULID." });
            }

            if (!DateOnly.TryParse(request.PostingDate, out var postingDate))
            {
                return Results.BadRequest(new { code = "INVALID_DATE", message = "Posting date is not yyyy-MM-dd." });
            }

            try
            {
                var outcome = await bus.SendAsync(
                    new PingCommand(commandId, request.Message, postingDate),
                    context,
                    cancellationToken);

                return Results.Ok(new PingResponse(
                    outcome.Replayed,
                    outcome.Result.Message,
                    outcome.Result.Period,
                    outcome.Result.AppliedAt));
            }
            catch (FinviaDomainException refusal)
            {
                return ApiErrors.From(refusal);
            }
        });

        return app;
    }
}
