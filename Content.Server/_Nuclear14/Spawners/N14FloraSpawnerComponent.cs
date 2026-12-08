using Robust.Shared.Prototypes;

namespace Content.Server._Nuclear14.Spawners;

[RegisterComponent, EntityCategory("Spawner")]
public sealed partial class N14FloraSpawnerComponent : Component
{
    [DataField]
    public List<EntProtoId> TreePrototypes { get; set; } = new();

    [DataField]
    public List<EntProtoId> RockPrototypes { get; set; } = new();

    /// <summary>
    /// Extra entity prototypes to spawn randomly (optional).
    /// </summary>
    [DataField]
    public List<EntProtoId> MiscPrototypes { get; set; } = new();

    /// <summary>
    /// Decal prototype IDs to scatter. Supports explicit IDs.
    /// </summary>
    [DataField]
    public List<string> Decals { get; set; } = new();

    /// <summary>
    /// Decal prototype IDs that should spawn in clusters (e.g. grass).
    /// </summary>
    [DataField]
    public List<string> ClusterDecals { get; set; } = new();

    /// <summary>
    /// If true, adds all decal prototypes whose ID starts with "Flora".
    /// </summary>
    [DataField]
    public bool IncludeAllFloraDecals { get; set; } = true;

    /// <summary>
    /// If true, adds Drought decals except excluded numbers.
    /// </summary>
    [DataField]
    public bool IncludeDroughtDecals { get; set; } = true;

    [DataField]
    public List<int> DroughtExclude { get; set; } = new() { 18, 27, 28 };

    [DataField]
    public int MinTrees { get; set; } = 2;
    [DataField]
    public int MaxTrees { get; set; } = 5;
    [DataField]
    public int MinRocks { get; set; } = 1;
    [DataField]
    public int MaxRocks { get; set; } = 3;
    [DataField]
    public int MinMisc { get; set; } = 0;
    [DataField]
    public int MaxMisc { get; set; } = 2;

    [DataField]
    public int MinScatterDecals { get; set; } = 8;
    [DataField]
    public int MaxScatterDecals { get; set; } = 18;

    [DataField]
    public int MinGrassClusters { get; set; } = 3;
    [DataField]
    public int MaxGrassClusters { get; set; } = 6;
    [DataField]
    public int MinGrassPerCluster { get; set; } = 4;
    [DataField]
    public int MaxGrassPerCluster { get; set; } = 10;

    [DataField]
    public float Radius { get; set; } = 4.5f;

    /// <summary>
    /// Minimum decals to place around each spawned tree/rock.
    /// </summary>
    [DataField]
    public int MinDecalsAroundEntity { get; set; } = 2;
    [DataField]
    public int MaxDecalsAroundEntity { get; set; } = 5;

    [DataField]
    public bool DeleteAfterSpawn { get; set; } = true;

    [ViewVariables]
    public bool Spawned;
}
