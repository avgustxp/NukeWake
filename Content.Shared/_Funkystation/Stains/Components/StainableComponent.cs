using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._Funkystation.Stains.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class StainableComponent : Component
{
    [DataField]
    public string SolutionName = "stain";

    /// <summary>
    /// If false, this item cannot receive stains (but existing stain data is ignored).
    /// </summary>
    [DataField]
    public bool CanBeStained = true;

    [DataField]
    public FixedPoint2 MaxStainVolume = FixedPoint2.New(10);

    [DataField]
    public FixedPoint2 SpillTransferAmount = 0.1f;

    [DataField]
    public float WringDoAfterDuration = 5f;

    [DataField]
    public float WashDoAfterDuration = 4f;

    [DataField]
    public Dictionary<string, List<PrototypeLayerData>> ClothingVisuals = new();

    [DataField]
    public Dictionary<string, List<PrototypeLayerData>> ItemVisuals = new();

    [DataField]
    public List<PrototypeLayerData> IconVisuals = new();

    [ViewVariables]
    public HashSet<string> RevealedLayers = new();

    [DataField]
    public float StainChance = 0.3f;

    /// <summary>
    /// How much stain volume has already been wrung out. Capped by MaxWringFraction of solution max volume.
    /// </summary>
    [ViewVariables]
    public FixedPoint2 WrungVolume = FixedPoint2.Zero;

    /// <summary>
    /// Maximum fraction of max stain volume that can be removed by wringing.
    /// </summary>
    [DataField]
    public float MaxWringFraction = 0.5f;

    /// <summary>
    /// Fraction of max stain volume removed per bucket wash stage.
    /// </summary>
    [DataField]
    public float WashFractionPerStage = 0.20f;

    /// <summary>
    /// Cleaner reagent amount required to fully clean 100% contamination of one clothing unit.
    /// </summary>
    [DataField]
    public FixedPoint2 CleanerPerFullClean = FixedPoint2.New(5);

    /// <summary>
    /// Stable color used for stain visuals to avoid sharp flicker when mixed reagents are applied.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Color? StainColor;

    /// <summary>
    /// Current stain fill (0..1) for client visuals. Networked so icon/equipped sprites update immediately.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float StainFill;

    /// <summary>
    /// When the item was first stained (used for drying visuals).
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan StainStartTime;

    /// <summary>
    /// Minimum delay between stain applications from sources.
    /// </summary>
    [DataField]
    public TimeSpan StainCooldown = TimeSpan.FromSeconds(2);

    [ViewVariables]
    public TimeSpan NextStainTime;
}

[Serializable, NetSerializable]
public sealed partial class WringStainDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class WashStainDoAfterEvent : SimpleDoAfterEvent;

