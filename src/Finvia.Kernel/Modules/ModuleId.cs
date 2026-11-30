namespace Finvia.Kernel.Modules;

/// <summary>
/// Stable identity of a domain module, for example <c>ACC</c>.
/// Mirrors the module registry in <c>02-SYSTEM-ARCHITECTURE</c> §2.1; it is an identity, never an ordinal.
/// </summary>
public readonly record struct ModuleId
{
    private ModuleId(string value) => Value = value;

    /// <summary>Gets the identifier text, or an empty string for an uninitialised value.</summary>
    public string Value { get; }

    /// <summary>Creates a validated module identifier.</summary>
    /// <param name="value">Two to four upper-case ASCII letters.</param>
    /// <returns>The validated identifier.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is not a valid module code.</exception>
    public static ModuleId Create(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A module id is required.", nameof(value));
        }

        if (value.Length is < 2 or > 4)
        {
            throw new ArgumentException("A module id is two to four characters.", nameof(value));
        }

        foreach (var character in value)
        {
            if (character is < 'A' or > 'Z')
            {
                throw new ArgumentException("A module id uses upper-case ASCII letters only.", nameof(value));
            }
        }

        return new ModuleId(value);
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}
