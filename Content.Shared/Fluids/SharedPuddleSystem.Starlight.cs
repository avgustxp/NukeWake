using Content.Shared._Funkystation.Fluids;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Gravity;
using Content.Shared.Inventory;
using Content.Shared.Standing;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Shared.Fluids;

public abstract partial class SharedPuddleSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;

    private void InitializeStarlightStains()
    {
        SubscribeLocalEvent<PuddleComponent, StartCollideEvent>(OnStepInPuddle);
    }

    private void OnStepInPuddle(Entity<PuddleComponent> ent, ref StartCollideEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if (!ent.Comp.CausesStains)
            return;

        var stepper = args.OtherEntity;

        if (!_solutionContainerSystem.ResolveSolution(ent.Owner, ent.Comp.SolutionName, ref ent.Comp.Solution, out var solution))
            return;

        if (solution.Volume <= FixedPoint2.Zero)
            return;

        if (TryComp<PhysicsComponent>(stepper, out var physicsComp)
            && (physicsComp.BodyStatus == BodyStatus.InAir || _gravity.IsWeightless(stepper)))
            return;

        EntityUid target;
        if (_standing.IsDown(stepper))
            target = stepper;
        else if (_inventory.TryGetSlotEntity(stepper, "shoes", out var shoes) && shoes is { } shoeUid)
            target = shoeUid;
        else
            return;

        var spilledEvent = new SpilledOnEvent(ent.Owner, solution);
        RaiseLocalEvent(target, spilledEvent);
    }
}
