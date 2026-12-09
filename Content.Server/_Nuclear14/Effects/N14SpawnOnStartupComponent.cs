using Robust.Shared.Prototypes;

namespace Content.Server._Nuclear14.Effects;

[RegisterComponent]
public sealed partial class N14SpawnOnStartupComponent : Component
{
    [DataField]
    public List<EntProtoId> Prototypes { get; set; } = new();

    [DataField]
    public List<EntProtoId> GuaranteedPrototypes { get; set; } = new();

    [DataField]
    public int MinCount { get; set; } = 2;

    [DataField]
    public int MaxCount { get; set; } = 5;
}
