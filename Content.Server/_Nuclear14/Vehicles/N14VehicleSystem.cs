using System.Numerics;
using Content.Server.Camera;
using Content.Shared._Nuclear14.Vehicles;
using Content.Shared.Audio;
using Content.Shared.Buckle.Components;
using Content.Shared.Camera;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Nuclear14.Vehicles;

/// <summary>
/// Handles fuel consumption, refuelling and collision feedback for <see cref="N14VehicleComponent"/>.
/// </summary>
public sealed partial class N14VehicleSystem : SharedN14VehicleSystem
{
    [Dependency] private readonly SharedAmbientSoundSystem _ambient = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly CameraRecoilSystem _camera = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<N14VehicleComponent, StartCollideEvent>(OnVehicleCollide);
        SubscribeLocalEvent<N14VehicleComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<N14VehicleWreckComponent, InteractUsingEvent>(OnWreckInteractUsing);
        SubscribeLocalEvent<N14VehicleWreckComponent, N14VehicleRepairDoAfterEvent>(OnWreckRepairFinished);
    }

    protected override void OnMapInit(Entity<N14VehicleComponent> ent, ref MapInitEvent args)
    {
        base.OnMapInit(ent, ref args);

        if (ent.Comp.OverlayPrototype is not { } prototype)
            return;

        var overlay = Spawn(prototype, Transform(ent.Owner).Coordinates);
        _transform.SetParent(overlay, ent.Owner);
        ent.Comp.Overlay = overlay;
    }

    protected override void OnShutdown(Entity<N14VehicleComponent> ent, ref ComponentShutdown args)
    {
        base.OnShutdown(ent, ref args);

        if (ent.Comp.Overlay is not { } overlay || TerminatingOrDeleted(overlay))
            return;

        ent.Comp.Overlay = null;
        QueueDel(overlay);
    }

    private void OnVehicleCollide(Entity<N14VehicleComponent> ent, ref StartCollideEvent args)
    {
        if (ent.Comp.Driver is not { } driver || TerminatingOrDeleted(driver))
            return;

        if (!args.OurFixture.Hard || !args.OtherFixture.Hard)
            return;

        var other = args.OtherEntity;
        if (other == driver || other == ent.Owner)
            return;

        // Ignore the rider/entities strapped to this vehicle.
        if (TryComp<BuckleComponent>(other, out var otherBuckle) && otherBuckle.BuckledTo == ent.Owner)
            return;

        var velocity = args.OurBody.LinearVelocity;
        var relativeVelocity = velocity - args.OtherBody.LinearVelocity;
        var relativeSpeed = relativeVelocity.Length();

        // Require the vehicle itself to be moving and the impact to be hard enough.
        if (velocity.LengthSquared() < 0.5f * 0.5f || relativeSpeed < ent.Comp.CollisionMinimumSpeed)
            return;

        var now = _timing.CurTime;
        if (now - ent.Comp.LastCollision < TimeSpan.FromSeconds(ent.Comp.CollisionCooldown))
            return;

        ent.Comp.LastCollision = now;

        // Impact intensity: 1.0 at the threshold, growing with excess speed.
        var intensity = Math.Clamp(relativeSpeed / ent.Comp.CollisionMinimumSpeed, 1f, 3.5f);

        // Heavy metallic impact sound, lower pitched and louder for harder hits.
        _audio.PlayPvs(
            ent.Comp.CollisionSound,
            ent.Owner,
            AudioParams.Default
                .WithVariation(0.15f)
                .WithPitchScale(Math.Clamp(1.15f - 0.16f * intensity, 0.65f, 1.1f))
                .WithVolume(Math.Clamp(-8f + 4.5f * intensity, -8f, 4f)));

        // Sparks at the point of impact.
        Spawn("EffectSparks", Transform(ent.Owner).Coordinates);

        // Kick the driver's camera in the direction of travel on impact.
        if (HasComp<CameraRecoilComponent>(driver) && velocity.LengthSquared() > 0.001f)
        {
            var kick = velocity.Normalized() * ent.Comp.CollisionKickStrength * intensity;
            _camera.KickCamera(driver, kick);
        }

        // Damage both the vehicle and the obstacle based on excess relative speed.
        var excess = relativeSpeed - ent.Comp.CollisionMinimumSpeed;
        var impactDamage = excess * ent.Comp.CollisionDamagePerSpeed;
        if (impactDamage > 0.1f)
        {
            var blunt = _prototypes.Index<DamageTypePrototype>("Blunt");
            _damageable.TryChangeDamage(ent.Owner, new DamageSpecifier(blunt, FixedPoint2.New(impactDamage)));

            if (HasComp<DamageableComponent>(other) && !HasComp<MobStateComponent>(other))
                _damageable.TryChangeDamage(other, new DamageSpecifier(blunt, FixedPoint2.New(impactDamage * 0.5f)), origin: ent.Owner);
        }

        // Knock down any mob the vehicle rams at speed.
        if (relativeSpeed >= ent.Comp.CollisionKnockdownSpeed && HasComp<MobStateComponent>(other))
        {
            _stun.TryKnockdown(other, TimeSpan.FromSeconds(Math.Clamp(0.8f * intensity, 1f, 3f)), true, DropHeldItemsBehavior.DropIfStanding);
        }

        // Slow down after collision
        _physics.SetLinearVelocity(ent.Owner, velocity * 0.25f);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<N14VehicleComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var vehicle, out var mover))
        {
            if (!TryGetFuel(uid, vehicle, out var fuelEntity, out var fuel)
                || fuelEntity is not { } fuelSolution
                || fuel == null)
            {
                continue;
            }

            if (vehicle.RequiresFuel
                && vehicle.Driver != null
                && mover.HeldMoveButtons != MoveButtons.None
                && fuel.Volume > 0)
            {
                var consumption = FixedPoint2.New(vehicle.FuelConsumption * frameTime);
                if (mover.Sprinting)
                    consumption *= FixedPoint2.New(3f);
                if (consumption > 0)
                    Solution.RemoveReagent(fuelSolution, vehicle.FuelReagent, consumption);
            }

            var hasFuel = !vehicle.RequiresFuel || fuel.Volume > 0;
            if (hasFuel != vehicle.HasFuel)
            {
                vehicle.HasFuel = hasFuel;
                ActionBlocker.UpdateCanMove(uid);

                if (vehicle.Driver is { } driver)
                {
                    _popup.PopupClient(
                        Loc.GetString(hasFuel ? "n14-vehicle-refuelled" : "n14-vehicle-out-of-fuel"),
                        uid,
                        driver);
                }
            }

            _ambient.SetAmbience(uid, vehicle.Driver != null && hasFuel);
        }
    }

    private void OnInteractUsing(Entity<N14VehicleComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!TryComp<DrainableSolutionComponent>(args.Used, out _)
            || !Solution.TryGetDrainableSolution(args.Used, out var sourceEntity, out var source)
            || !Solution.TryGetSolution(ent.Owner, ent.Comp.FuelSolution, out var targetEntity, out var target))
        {
            return;
        }

        var reagent = new ReagentId(ent.Comp.FuelReagent, null);
        if (!source.TryGetReagentQuantity(reagent, out var available) || available <= 0)
            return;

        if (target.AvailableVolume <= 0)
        {
            _popup.PopupClient(Loc.GetString("n14-vehicle-tank-full"), ent, args.User);
            args.Handled = true;
            return;
        }

        var amount = FixedPoint2.Min(available, target.AvailableVolume);
        if (!Solution.RemoveReagent(sourceEntity.Value, ent.Comp.FuelReagent, amount))
            return;

        if (!Solution.TryAddReagent(targetEntity.Value, ent.Comp.FuelReagent, amount, out var accepted) || accepted <= 0)
            return;

        _popup.PopupClient(Loc.GetString("n14-vehicle-refuelled-with", ("amount", accepted)), ent, args.User);
        args.Handled = true;
    }

    private void OnWreckInteractUsing(Entity<N14VehicleWreckComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<ToolComponent>(args.Used))
            return;

        if (_tool.UseTool(
                args.Used,
                args.User,
                ent.Owner,
                ent.Comp.RepairTime,
                ent.Comp.ToolQuality,
                new N14VehicleRepairDoAfterEvent(),
                ent.Comp.FuelCost))
        {
            args.Handled = true;
        }
    }

    private void OnWreckRepairFinished(Entity<N14VehicleWreckComponent> ent, ref N14VehicleRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || TerminatingOrDeleted(ent.Owner))
            return;

        args.Handled = true;

        var xform = Transform(ent.Owner);
        var coordinates = xform.Coordinates;
        var rotation = xform.LocalRotation;
        var prototype = ent.Comp.VehiclePrototype;

        var vehicle = Spawn(prototype, coordinates);
        _transform.SetLocalRotation(vehicle, rotation);

        QueueDel(ent.Owner);
        _popup.PopupEntity(Loc.GetString("n14-vehicle-repaired"), vehicle, args.User);
    }
}
