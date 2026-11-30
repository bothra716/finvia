using Microsoft.EntityFrameworkCore;

namespace Finvia.Persistence.Model;

/// <summary>
/// A module's contribution to the shared relational model.
/// </summary>
/// <remarks>
/// One <see cref="FinviaDbContext"/> holds every module's tables because exactly one transaction must
/// span every module a command touches (<c>AD-05</c>, <c>NFR-DAT-02</c>). Ownership stays with the
/// module: its entities and mappings live in its own project, and the context composes them.
/// </remarks>
public interface IModelContributor
{
    /// <summary>Gets the code of the module that owns these tables, for diagnostics.</summary>
    string ModuleCode { get; }

    /// <summary>Applies the module's entity mappings.</summary>
    /// <param name="modelBuilder">The model being built.</param>
    void Configure(ModelBuilder modelBuilder);
}
