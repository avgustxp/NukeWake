using Robust.Shared.GameStates;

namespace Content.Shared.Item.ItemToggle.Components;

/// <summary>
/// Handles changes to GunComponent when the item is toggled.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(ItemToggleGunSystems)), AutoGenerateComponentState]
public sealed partial class ItemToggleGunComponent : Component
{
    /// <summary>
    /// Fire rate when the gun is "inactive".
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadWrite), DataField("InactiveWeaponFireRate")]
    public float InactiveWeaponFireRate = 1f;

    /// <summary>
    /// Speed modifier applied to the user when the gun is "active".
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadWrite), DataField("ActivatedSpeedModifier")]
    public float ActivatedSpeedModifier = 0.1f;

    /// <summary>
    /// Fire rate when the gun is "active".
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadWrite), DataField("ActivatedFireRate")]
    public float ActivatedFireRate = 7f;
}
