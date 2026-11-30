namespace Finvia.Kernel.Modules;

/// <summary>
/// A registered domain module. The host discovers implementations and composes them in
/// <see cref="ModuleDescriptor.CompositionOrder"/>; a module that is not registered cannot be reached
/// (<c>02-SYSTEM-ARCHITECTURE</c> §3.3).
/// </summary>
public interface IModule
{
    /// <summary>Gets the module descriptor.</summary>
    ModuleDescriptor Descriptor { get; }
}
