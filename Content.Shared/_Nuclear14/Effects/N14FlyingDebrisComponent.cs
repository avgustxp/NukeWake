namespace Content.Shared._Nuclear14.Effects;

[RegisterComponent]
public sealed partial class N14FlyingDebrisComponent : Component
{
    [DataField]
    public float MinSpeed { get; set; } = 5f;

    [DataField]
    public float MaxSpeed { get; set; } = 10f;

    [DataField]
    public float MinAngularVelocity { get; set; } = -8f;

    [DataField]
    public float MaxAngularVelocity { get; set; } = 8f;

    [DataField]
    public float Lifetime { get; set; } = 2.0f;

    [DataField]
    public float FadeDuration { get; set; } = 1.2f;

    public float Age;
    public float StartAlpha = 1f;
    public bool Initialized;
}
