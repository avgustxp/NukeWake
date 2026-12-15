using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Nuclear14.Vehicles;

/// <summary>
/// A single-seat vehicle that is driven by a buckled rider and requires fuel to move.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class N14VehicleComponent : Component
{
    /// <summary>
    /// Entity that is currently driving this vehicle.
    /// </summary>
    [ViewVariables]
    public EntityUid? Driver;

    /// <summary>
    /// Whether the vehicle actually consumes fuel. Kept configurable for mapping/event vehicles.
    /// </summary>
    [DataField]
    public bool RequiresFuel = true;

    /// <summary>
    /// Name of the solution used as the fuel tank.
    /// </summary>
    [DataField]
    public string FuelSolution = "fuel";

    /// <summary>
    /// Reagent that is accepted as fuel.
    /// </summary>
    [DataField]
    public string FuelReagent = "WeldingFuel";

    /// <summary>
    /// Fuel units consumed per second while the driver is holding a movement key.
    /// </summary>
    [DataField]
    public float FuelConsumption = 1f;

    /// <summary>
    /// Rider offset (local coordinates) when the vehicle faces south.
    /// </summary>
    [DataField]
    public Vector2 BuckleOffsetSouth;

    /// <summary>
    /// Rider offset (local coordinates) when the vehicle faces north.
    /// </summary>
    [DataField]
    public Vector2 BuckleOffsetNorth;

    /// <summary>
    /// Rider offset (local coordinates) when the vehicle faces east.
    /// </summary>
    [DataField]
    public Vector2 BuckleOffsetEast;

    /// <summary>
    /// Rider offset (local coordinates) when the vehicle faces west.
    /// </summary>
    [DataField]
    public Vector2 BuckleOffsetWest;

    /// <summary>
    /// Optional visual overlay prototype spawned and parented to the vehicle.
    /// Used for parts of the vehicle that must render above its rider (e.g. a direction-specific front sprite).
    /// </summary>
    [DataField]
    public EntProtoId? OverlayPrototype;

    /// <summary>
    /// Minimum relative impact speed (in tiles/second) before a collision is registered.
    /// </summary>
    [DataField]
    public float CollisionMinimumSpeed = 2.2f;

    /// <summary>
    /// Minimum time in seconds between two collision feedback events on this vehicle.
    /// </summary>
    [DataField]
    public float CollisionCooldown = 0.4f;

    /// <summary>
    /// Blunt damage dealt to the vehicle per unit of excess relative speed.
    /// </summary>
    [DataField]
    public float CollisionDamagePerSpeed = 3f;

    /// <summary>
    /// How strongly the rider's camera is kicked on impact, scaled by impact intensity.
    /// </summary>
    [DataField]
    public float CollisionKickStrength = 1.5f;

    /// <summary>
    /// Minimum relative speed at which a collided mob is knocked down.
    /// </summary>
    [DataField]
    public float CollisionKnockdownSpeed = 3.5f;

    /// <summary>
    /// Sound played when the vehicle hits something hard.
    /// </summary>
    [DataField]
    public SoundSpecifier CollisionSound = new SoundCollectionSpecifier("MetalCrunch");

    /// <summary>
    /// Cached server-side fuel state, used to react to running out of / refilling fuel.
    /// </summary>
    [ViewVariables]
    public bool HasFuel = true;

    /// <summary>
    /// Server-side timestamp of the last collision feedback event.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastCollision;

    /// <summary>
    /// Server-side reference to the spawned overlay entity, if any.
    /// </summary>
    [ViewVariables]
    public EntityUid? Overlay;
}
