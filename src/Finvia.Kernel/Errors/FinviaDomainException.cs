namespace Finvia.Kernel.Errors;

/// <summary>
/// A refused domain operation, carrying the stable code a client can branch on.
/// </summary>
public sealed class FinviaDomainException : Exception
{
    /// <summary>Initialises the exception.</summary>
    /// <param name="code">Stable error code from <see cref="FinviaErrorCodes"/>.</param>
    /// <param name="message">Human-readable explanation.</param>
    public FinviaDomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Initialises the exception with an inner cause.</summary>
    /// <param name="code">Stable error code from <see cref="FinviaErrorCodes"/>.</param>
    /// <param name="message">Human-readable explanation.</param>
    /// <param name="innerException">The underlying failure.</param>
    public FinviaDomainException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>Gets the stable error code.</summary>
    public string Code { get; }
}
