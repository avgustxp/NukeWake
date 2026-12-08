using Robust.Shared.Prototypes;

namespace Content.Server._Nuclear14.Spawners;

[RegisterComponent, EntityCategory("Spawner")]
public sealed partial class N14RuinGeneratorComponent : Component
{
    /// <summary>
    /// Wall prototypes to pick from for the outer shell of the ruin.
    /// Only prototypes whose ID starts with "N14" will be spawned.
    /// </summary>
    [DataField]
    public List<EntProtoId> WallPrototypes { get; set; } = new();

    /// <summary>
    /// Debris/prop prototypes to scatter inside and around the ruin.
    /// Only prototypes whose ID starts with "N14" will be spawned.
    /// </summary>
    [DataField]
    public List<EntProtoId> DebrisPrototypes { get; set; } = new();

    /// <summary>
    /// Floor tile IDs to place under the ruin footprint. Tile prototypes do not need the N14 prefix.
    /// </summary>
    [DataField]
    public List<string> FloorTiles { get; set; } = new();

    [DataField]
    public int MinWidth { get; set; } = 4;

    [DataField]
    public int MaxWidth { get; set; } = 8;

    [DataField]
    public int MinHeight { get; set; } = 4;

    [DataField]
    public int MaxHeight { get; set; } = 8;

    /// <summary>
    /// Chance to place a wall on a perimeter tile that was not turned into a gap.
    /// </summary>
    [DataField]
    public float WallChance { get; set; } = 0.78f;

    /// <summary>
    /// Chance to place debris on an interior tile.
    /// </summary>
    [DataField]
    public float DebrisChance { get; set; } = 0.12f;

    /// <summary>
    /// Chance that a perimeter tile is missing to make the building look destroyed.
    /// </summary>
    [DataField]
    public float GapChance { get; set; } = 0.35f;

    /// <summary>
    /// Chance to place debris on a perimeter gap tile.
    /// </summary>
    [DataField]
    public float GapDebrisChance { get; set; } = 0.20f;

    [DataField]
    public bool DeleteAfterSpawn { get; set; } = true;

    [ViewVariables]
    public bool Spawned;
}
