using System;
using Robust.Shared.GameObjects;

namespace Content.Client._Forge.Species;

/// <summary>
///     Thin entity-system facade over <see cref="SpeciesStateManager"/> so UI code can access
///     species unlock and slot data through the entity manager like other client systems.
/// </summary>
public sealed class SpeciesStateSystem : EntitySystem
{
    [Dependency] private readonly SpeciesStateManager _manager = default!;

    public event Action? Updated
    {
        add => _manager.Updated += value;
        remove => _manager.Updated -= value;
    }

    public bool IsUnlocked(string species)
    {
        return _manager.IsUnlocked(species);
    }

    /// <summary>
    ///     Returns the number of free slots, or null if the species has no configured limit.
    /// </summary>
    public int? GetRemainingSlots(string species)
    {
        return _manager.GetRemainingSlots(species);
    }
}
