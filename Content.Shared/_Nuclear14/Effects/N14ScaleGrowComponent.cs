using Robust.Shared.GameStates;

namespace Content.Shared._Nuclear14.Effects;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class N14ScaleGrowComponent : Component
{
    [DataField, AutoNetworkedField]
    public float StartScale { get; set; } = 0.2f;

    [DataField, AutoNetworkedField]
    public float EndScale { get; set; } = 1f;

    [DataField, AutoNetworkedField]
    public float Duration { get; set; } = 0.8f;

    public float Age;
    public bool Initialized;
}
