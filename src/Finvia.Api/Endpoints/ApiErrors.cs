using Finvia.Kernel.Errors;

namespace Finvia.Api.Endpoints;

/// <summary>Maps a refused domain operation onto an HTTP response with its stable code.</summary>
public static class ApiErrors
{
    /// <summary>Builds the response.</summary>
    /// <param name="refusal">The refusal.</param>
    /// <returns>The result to return from the endpoint.</returns>
    /// <remarks>
    /// The code is the contract, not the message: a client branches on <c>PERMISSION_DENIED</c> or
    /// <c>PERIOD_LOCKED</c>, and a reworded message never breaks it.
    /// </remarks>
    public static IResult From(FinviaDomainException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        var status = refusal.Code switch
        {
            FinviaErrorCodes.PermissionDenied => StatusCodes.Status403Forbidden,
            FinviaErrorCodes.InvalidCredentials
                or FinviaErrorCodes.AccountInactive
                or FinviaErrorCodes.AccountLockedOut
                or FinviaErrorCodes.SessionInvalid => StatusCodes.Status401Unauthorized,
            FinviaErrorCodes.NotFound or FinviaErrorCodes.CompanyScopeRequired => StatusCodes.Status404NotFound,
            FinviaErrorCodes.CompanyInactive or FinviaErrorCodes.CompanyMismatch => StatusCodes.Status403Forbidden,
            FinviaErrorCodes.DuplicateKey
                or FinviaErrorCodes.IdempotencyConflict
                or FinviaErrorCodes.PeriodLocked
                or FinviaErrorCodes.PeriodNotFound => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };

        return Results.Json(new { code = refusal.Code, message = refusal.Message }, statusCode: status);
    }
}
