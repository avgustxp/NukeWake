using Robust.Shared.GameObjects;
using Robust.Shared.ViewVariables;

namespace Content.Server._N14.StealthBoy;

[RegisterComponent]
public sealed partial class N14StealthBoyComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(240);

    [DataField]
    public float Visibility = 0.1f;

    [ViewVariables]
    public EntityUid? Wearer;

    [ViewVariables]
    public TimeSpan? EndTime;

    [ViewVariables]
    public bool AddedStealth;

    // НОВОЕ: Ссылка на игрока, который активировал устройство
    [ViewVariables]
    public EntityUid? User;
}
