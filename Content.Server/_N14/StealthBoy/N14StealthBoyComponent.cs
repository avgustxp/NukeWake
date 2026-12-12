using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.ViewVariables;

namespace Content.Server._N14.StealthBoy;

[RegisterComponent]
public sealed partial class N14StealthBoyComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(120);

    [DataField]
    public float Visibility = 0.1f;

    /// <summary>
    ///     Sound played to the wearer when the device is switched on.
    /// </summary>
    [DataField]
    public SoundSpecifier? ActivateSound;

    [ViewVariables]
    public EntityUid? Wearer;

    [ViewVariables]
    public TimeSpan? EndTime;

    [ViewVariables]
    public bool AddedStealth;

    [ViewVariables]
    public EntityUid? User;

    /// <summary>
    ///     Charge drained from the installed power cell every second.
    ///     Set on activation so the whole cell is consumed over <see cref="Duration"/>.
    /// </summary>
    [ViewVariables]
    public float DrainPerSecond;

    /// <summary>
    ///     Unflushed cloaked time used for the Shadow species unlock.
    /// </summary>
    [ViewVariables]
    public float PendingStealthTime;
}
