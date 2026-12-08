using Content.Shared._CMU14.ZLevels.Core.EntitySystems;
using Robust.Shared.GameStates;

namespace Content.Shared._CMU14.ZLevels.Core.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true), UnsavedComponent, Access(typeof(CMUZLevelShootingSystem))]
public sealed partial class CMUZLevelShooterComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool ShootDown;

    /// <summary>
    /// The cursor is over the level below through an opening. The client keeps this
    /// synced so shooting down works without a hotkey, while <see cref="ShootDown"/>
    /// stays available for entities such as the Blackfoot door gun.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool AimDown;
}
