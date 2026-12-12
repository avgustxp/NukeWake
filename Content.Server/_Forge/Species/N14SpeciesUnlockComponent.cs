using Robust.Shared.GameObjects;

namespace Content.Server._Forge.Species;

/// <summary>
///     Marks an item as able to permanently unlock a species for the player who uses it.
/// </summary>
[RegisterComponent]
public sealed partial class N14SpeciesUnlockComponent : Component
{
    /// <summary>
    ///     Species prototype id that is unlocked.
    /// </summary>
    [DataField(required: true)]
    public string Species = string.Empty;
}
