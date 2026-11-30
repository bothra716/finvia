namespace Finvia.Modules.Security.Authorization;

/// <summary>
/// Marks a field whose value is masked unless the reader holds a named permission (<c>06</c> §2.4).
/// </summary>
/// <remarks>
/// Masking is declared on the field, not decided at each call site: a report, an export and an API
/// response then agree, and a new reader cannot forget the rule.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class SensitiveFieldAttribute : Attribute
{
    /// <summary>Initialises the attribute.</summary>
    /// <param name="permission">The permission that reveals the unmasked value.</param>
    /// <param name="visibleTrailing">How many trailing characters stay visible.</param>
    public SensitiveFieldAttribute(string permission, int visibleTrailing = 4)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        ArgumentOutOfRangeException.ThrowIfNegative(visibleTrailing);

        Permission = permission;
        VisibleTrailing = visibleTrailing;
    }

    /// <summary>Gets the permission that reveals the value.</summary>
    public string Permission { get; }

    /// <summary>Gets how many trailing characters stay visible.</summary>
    public int VisibleTrailing { get; }
}

/// <summary>Masks values for readers who do not hold the field's permission.</summary>
public interface IFieldMasker
{
    /// <summary>Returns the value, or its masked form when the reader may not see it.</summary>
    /// <param name="permission">The permission the field requires.</param>
    /// <param name="value">The stored value.</param>
    /// <param name="permissions">The reader's permission set.</param>
    /// <returns>The value as the reader may see it.</returns>
    string? Mask(string permission, string? value, IReadOnlySet<string> permissions);
}

/// <summary>The default masking rule.</summary>
/// <remarks>
/// A reader without the permission sees only the last <c>visibleTrailing</c> characters, which is enough
/// to recognise an account they already know and not enough to reconstruct one they do not. A value no
/// longer than the visible tail is masked entirely, because revealing all of a short value reveals it.
/// </remarks>
public sealed class FieldMasker : IFieldMasker
{
    private const char MaskCharacter = '*';

    /// <inheritdoc />
    public string? Mask(string permission, string? value, IReadOnlySet<string> permissions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        ArgumentNullException.ThrowIfNull(permissions);

        if (value is null || permissions.Contains(permission))
        {
            return value;
        }

        return MaskValue(value, 4);
    }

    /// <summary>Masks a value, keeping a visible trailing tail.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="visibleTrailing">How many trailing characters stay visible.</param>
    /// <returns>The masked value.</returns>
    public static string MaskValue(string value, int visibleTrailing)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(visibleTrailing);

        if (value.Length <= visibleTrailing)
        {
            return new string(MaskCharacter, value.Length == 0 ? 0 : Math.Max(value.Length, 4));
        }

        return string.Concat(new string(MaskCharacter, value.Length - visibleTrailing), value[^visibleTrailing..]);
    }

    /// <summary>Reads the permission a property declares, when it declares one.</summary>
    /// <param name="property">The property to inspect.</param>
    /// <returns>The declared permission, or <see langword="null"/> when the field is not sensitive.</returns>
    public static string? PermissionOf(System.Reflection.PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);

        return property.GetCustomAttributes(typeof(SensitiveFieldAttribute), inherit: true)
            .OfType<SensitiveFieldAttribute>()
            .Select(attribute => attribute.Permission)
            .FirstOrDefault();
    }
}
