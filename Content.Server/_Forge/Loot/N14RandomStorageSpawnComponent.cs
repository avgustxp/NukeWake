using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Server._Forge.Loot;

/// <summary>
///     Spawns a set of optional items directly into an entity's storage when the map initializes.
///     Attach this instead of duplicating large storage-fill prototypes when only a rare extra
///     item should be added to a container.
/// </summary>
[RegisterComponent]
public sealed partial class N14RandomStorageSpawnComponent : Component
{
    [DataField]
    public List<N14RandomStorageSpawnEntry> Entries = new();
}

[DataDefinition]
public sealed partial class N14RandomStorageSpawnEntry
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>
    ///     Independent chance (0-1) for this entry to spawn.
    /// </summary>
    [DataField]
    public float Probability = 1f;
}
