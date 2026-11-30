namespace Finvia.Contracts.Modules;

/// <summary>
/// Base marker for the single facade a module exposes across a module boundary
/// (<c>02-SYSTEM-ARCHITECTURE</c> §2.3). A module implements its facade; other modules and the host
/// consume it through this assembly, so no project reference ever crosses a module boundary.
/// </summary>
/// <remarks>
/// Deliberately empty at M0. Facade members are added with the milestone that introduces the behaviour;
/// the marker exists now so the boundary — and its architecture test — is enforced from the first commit.
/// </remarks>
public interface IModuleFacade
{
}
