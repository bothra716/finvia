namespace Finvia.Kernel.Time;

/// <summary>
/// The single source of "now" for the application.
/// </summary>
/// <remarks>
/// Time is a dependency, not an ambient call: statutory effective dates (<c>SR-3</c>), period locks and
/// audit ordering all depend on the instant a command is applied, and a test must be able to move it.
/// </remarks>
public interface IClock
{
    /// <summary>Gets the current instant in UTC.</summary>
    DateTimeOffset UtcNow { get; }
}

/// <summary>The process clock, always in UTC.</summary>
public sealed class SystemClock : IClock
{
    /// <summary>Gets the shared instance.</summary>
    public static SystemClock Instance { get; } = new();

    /// <inheritdoc />
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>A fixed clock, for tests and for replaying a command at its original instant.</summary>
public sealed class FixedClock : IClock
{
    /// <summary>Initialises the clock at an instant.</summary>
    /// <param name="utcNow">The instant to report.</param>
    public FixedClock(DateTimeOffset utcNow) => UtcNow = utcNow;

    /// <summary>Gets the next timestamp to report.</summary>
    public DateTimeOffset UtcNow { get; set; }
}
