namespace Content.Server._Nuclear14.Effects;

[RegisterComponent]
public sealed partial class N14SpawnCameraShakeComponent : Component
{
    [DataField]
    public float Range = 15f;

    [DataField]
    public float Strength = 30f;
}
