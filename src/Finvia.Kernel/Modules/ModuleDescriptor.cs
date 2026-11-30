namespace Finvia.Kernel.Modules;

/// <summary>
/// Identity, display name and composition order of a module.
/// The order is the fixed registration sequence of <c>02-SYSTEM-ARCHITECTURE</c> §3.3: migrations and
/// seed data depend on it, so it is data, not an accident of assembly ordering.
/// </summary>
public sealed record ModuleDescriptor
{
    /// <summary>Initialises a validated descriptor.</summary>
    /// <param name="id">The module identity.</param>
    /// <param name="name">The human-readable module name.</param>
    /// <param name="compositionOrder">One-based position in the composition sequence.</param>
    /// <exception cref="ArgumentException">Thrown when a field is invalid.</exception>
    public ModuleDescriptor(ModuleId id, string name, int compositionOrder)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
        {
            throw new ArgumentException("A module identity is required.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A module name is required.", nameof(name));
        }

        if (compositionOrder < 1)
        {
            throw new ArgumentException("A composition order is one or greater.", nameof(compositionOrder));
        }

        Id = id;
        Name = name;
        CompositionOrder = compositionOrder;
    }

    /// <summary>Gets the module identity.</summary>
    public ModuleId Id { get; }

    /// <summary>Gets the human-readable module name.</summary>
    public string Name { get; }

    /// <summary>Gets the one-based composition order.</summary>
    public int CompositionOrder { get; }
}
