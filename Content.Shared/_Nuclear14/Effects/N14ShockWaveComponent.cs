using Robust.Shared.GameStates;

namespace Content.Shared._Nuclear14.Effects;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class N14ShockWaveComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Duration { get; set; } = 1.2f;

    [DataField, AutoNetworkedField]
    public float StartRadius { get; set; } = 0.2f;

    [DataField, AutoNetworkedField]
    public float EndRadius { get; set; } = 8f;

    [DataField, AutoNetworkedField]
    public float Width { get; set; } = 0.8f;

    [DataField, AutoNetworkedField]
    public float StartAmplitude { get; set; } = 0.0f;

    [DataField, AutoNetworkedField]
    public float PeakAmplitude { get; set; } = 18f;

    [DataField, AutoNetworkedField]
    public float EndAmplitude { get; set; } = 0.0f;

    public float Age;
}
