using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Shared._Nuclear14.Vehicles;

/// <summary>
/// Shared handling for <see cref="N14VehicleComponent"/>: mounting/dismounting and fuel gating.
/// Fuel consumption and refuelling live in the server system.
/// </summary>
public abstract partial class SharedN14VehicleSystem : EntitySystem
{
    [Dependency] protected readonly ActionBlockerSystem ActionBlocker = default!;
    [Dependency] protected readonly SharedBuckleSystem Buckle = default!;
    [Dependency] protected readonly SharedMoverController Mover = default!;
    [Dependency] protected readonly SharedSolutionContainerSystem Solution = default!;
    [Dependency] protected readonly SharedTransformSystem Transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<N14VehicleComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<N14VehicleComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<N14VehicleComponent, StrapAttemptEvent>(OnStrapAttempt);
        SubscribeLocalEvent<N14VehicleComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<N14VehicleComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<N14VehicleComponent, UpdateCanMoveEvent>(OnUpdateCanMove);
        SubscribeLocalEvent<N14VehicleComponent, MoveEvent>(OnVehicleMove);
        SubscribeLocalEvent<N14VehicleComponent, ExaminedEvent>(OnExamined);
    }

    protected virtual void OnMapInit(Entity<N14VehicleComponent> ent, ref MapInitEvent args)
    {
        UpdateBuckleOffset(ent);
        ActionBlocker.UpdateCanMove(ent.Owner);
    }

    private void OnVehicleMove(Entity<N14VehicleComponent> ent, ref MoveEvent args)
    {
        if (args.NewRotation == args.OldRotation)
            return;

        UpdateBuckleOffset(ent);
    }

    private void UpdateBuckleOffset(Entity<N14VehicleComponent> ent)
    {
        if (!TryComp<StrapComponent>(ent.Owner, out var strap))
            return;

        var direction = Transform.GetWorldRotation(ent.Owner).GetCardinalDir();
        var offset = direction switch
        {
            Direction.South => ent.Comp.BuckleOffsetSouth,
            Direction.North => ent.Comp.BuckleOffsetNorth,
            Direction.East => ent.Comp.BuckleOffsetEast,
            Direction.West => ent.Comp.BuckleOffsetWest,
            _ => strap.BuckleOffset,
        };

        Buckle.SetBuckleOffset(ent.Owner, offset, strap);
    }

    private void OnExamined(Entity<N14VehicleComponent> ent, ref ExaminedEvent args)
    {
        if (!TryGetFuel(ent.Owner, ent.Comp, out _, out var fuel) || fuel == null)
            return;

        using (args.PushGroup(nameof(N14VehicleComponent)))
        {
            args.PushMarkup(Loc.GetString("n14-vehicle-examine-fuel",
                ("current", fuel.Volume),
                ("max", fuel.MaxVolume)));
        }
    }

    protected virtual void OnShutdown(Entity<N14VehicleComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Driver is not { } driver)
            return;

        ent.Comp.Driver = null;
        Buckle.TryUnbuckle(driver, driver, popup: false);
        Dismount(driver);
    }

    private void OnStrapAttempt(Entity<N14VehicleComponent> ent, ref StrapAttemptEvent args)
    {
        if (ent.Comp.Driver == null)
            return;

        args.Cancelled = true;
    }

    private void OnStrapped(Entity<N14VehicleComponent> ent, ref StrappedEvent args)
    {
        var driver = args.Buckle.Owner;

        if (ent.Comp.Driver != null || !HasComp<InputMoverComponent>(driver))
            return;

        ent.Comp.Driver = driver;
        UpdateBuckleOffset(ent);
        Mover.SetRelay(driver, ent.Owner);

        // Refresh movement gating now that the vehicle is occupied.
        ActionBlocker.UpdateCanMove(ent.Owner);
    }

    private void OnUnstrapped(Entity<N14VehicleComponent> ent, ref UnstrappedEvent args)
    {
        if (ent.Comp.Driver != args.Buckle.Owner)
            return;

        ent.Comp.Driver = null;
        Dismount(args.Buckle.Owner);
    }

    private void OnUpdateCanMove(Entity<N14VehicleComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (!ent.Comp.RequiresFuel)
            return;

        if (TryGetFuel(ent.Owner, ent.Comp, out _, out var fuel) && fuel != null && fuel.Volume <= 0)
            args.Cancel();
    }

    protected void Dismount(EntityUid driver)
    {
        if (!Exists(driver))
            return;

        RemComp<RelayInputMoverComponent>(driver);
    }

    protected bool TryGetFuel(EntityUid uid, N14VehicleComponent component, out Entity<SolutionComponent>? fuelEntity, out Solution? fuel)
    {
        fuelEntity = null;
        fuel = null;

        if (!Solution.TryGetSolution(uid, component.FuelSolution, out fuelEntity, out fuel))
            return false;

        return fuelEntity != null && fuel != null;
    }
}
