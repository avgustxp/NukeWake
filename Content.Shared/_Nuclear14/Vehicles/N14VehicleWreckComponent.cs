using Content.Shared.DoAfter;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Nuclear14.Vehicles;

/// <summary>
/// Marks a destroyed vehicle wreck that can be repaired back into a working vehicle.
/// </summary>
[RegisterComponent]
public sealed partial class N14VehicleWreckComponent : Component
{
    /// <summary>
    /// Vehicle prototype spawned when the wreck is repaired.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId VehiclePrototype = default!;

    /// <summary>
    /// Tool quality required to repair the wreck.
    /// </summary>
    [DataField]
    public string ToolQuality = "Welding";

    /// <summary>
    /// Base repair duration in seconds, modified by the tool's speed.
    /// </summary>
    [DataField]
    public float RepairTime = 5f;

    /// <summary>
    /// Amount of welding fuel consumed from the tool on completion.
    /// </summary>
    [DataField]
    public float FuelCost = 5f;
}

[Serializable, NetSerializable]
public sealed partial class N14VehicleRepairDoAfterEvent : SimpleDoAfterEvent
{
}
