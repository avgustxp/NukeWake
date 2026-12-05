using System;
using Content.Shared._Funkystation.Fluids;
using Content.Shared._Funkystation.Stains.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Clothing.Components;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Audio;

namespace Content.Shared._Funkystation.Stains.Systems;

[Serializable, NetSerializable]
public enum StainVisuals : byte
{
    Toggle
}

public abstract partial class SharedStainSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solution = null!;
    [Dependency] private SharedItemSystem _item = null!;
    [Dependency] private SharedAppearanceSystem _appearance = null!;
    [Dependency] private SharedContainerSystem _container = null!;
    [Dependency] private InventorySystem _inventory = null!;
    [Dependency] private SharedDoAfterSystem _doAfter = null!;
    [Dependency] private SharedPuddleSystem _puddle = null!;
    [Dependency] private SharedPopupSystem _popup = null!;
    [Dependency] private SharedHandsSystem _hands = null!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] protected IGameTiming Timing = default!;

    private static readonly string[] CleaningReagents = ["Abraxocleaner", "SpaceCleaner"];

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StainableComponent, SpilledOnEvent>(OnSpilledOn);
        SubscribeLocalEvent<StainableComponent, InventoryRelayedEvent<SpilledOnEvent>>(OnInventorySpilledOn);
        SubscribeLocalEvent<StainableComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<StainableComponent, WringStainDoAfterEvent>(OnWring);
        SubscribeLocalEvent<StainableComponent, WashStainDoAfterEvent>(OnWash);
        SubscribeLocalEvent<StainableComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<StainableComponent, SolutionChangedEvent>(OnSolutionChanged);
        SubscribeLocalEvent<StainableComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<RefillableSolutionComponent, GetVerbsEvent<UtilityVerb>>(OnGetBucketWashVerb);
    }

    private void OnSolutionChanged(Entity<StainableComponent> ent, ref SolutionChangedEvent args)
    {
        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out var stainSolution)
            || args.Solution.Owner != stainSolution.Value.Owner)
            return;

        if (args.Solution.Comp.Solution.Volume <= FixedPoint2.Zero)
        {
            ClearStainState(ent.Comp, clearWrung: false);
            ent.Comp.NextStainTime = TimeSpan.Zero;
        }
        else
        {
            SyncStainFill(ent.Comp, args.Solution.Comp.Solution);
        }

        UpdateVisuals(ent);
        OnStainSolutionChanged(ent, args.Solution);
    }

    private void OnInventorySpilledOn(EntityUid uid, StainableComponent component, InventoryRelayedEvent<SpilledOnEvent> args)
    {
        ApplySpill((uid, component), args.Args.Source, args.Args.Solution);
    }

    private void OnSpilledOn(EntityUid uid, StainableComponent component, SpilledOnEvent args)
    {
        ApplySpill((uid, component), args.Source, args.Solution);
    }

    private void ApplySpill(Entity<StainableComponent> ent, EntityUid source, Solution solution)
    {
        if (!ent.Comp.CanBeStained)
            return;

        if (IsStainBlocked(ent))
            return;

        if (Timing.CurTime < ent.Comp.NextStainTime)
            return;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out var stainSolution) &&
            !_solution.EnsureSolutionEntity(ent.Owner, ent.Comp.SolutionName, out stainSolution, ent.Comp.MaxStainVolume))
            return;

        var rand = new System.Random((int) Timing.CurTick.Value * 397 ^ GetNetEntity(ent.Owner).Id);
        if (rand.NextDouble() > ent.Comp.StainChance)
            return;

        if (stainSolution.Value.Comp.Solution.AvailableVolume <= FixedPoint2.Zero)
            return;

        var transfer = solution.Clone().SplitSolution(ent.Comp.SpillTransferAmount);

        for (var i = transfer.Contents.Count - 1; i >= 0; i--)
        {
            if (!_prototype.TryIndex<ReagentPrototype>(transfer.Contents[i].Reagent.Prototype, out var reagentProto)
                || !reagentProto.Stains
                || reagentProto.Absorbent)
            {
                transfer.RemoveReagent(transfer.Contents[i].Reagent, transfer.Contents[i].Quantity);
            }
        }

        if (transfer.Volume <= FixedPoint2.Zero)
            return;

        var available = stainSolution.Value.Comp.Solution.AvailableVolume;
        if (transfer.Volume > available)
            transfer.SplitSolution(transfer.Volume - available);

        if (transfer.Volume <= FixedPoint2.Zero)
            return;

        _solution.TryAddSolution(stainSolution.Value, transfer);
        if (ent.Comp.StainColor == null && _solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out _, out var stain))
        {
            ent.Comp.StainColor = stain.GetColor(_prototype);
            ent.Comp.StainStartTime = Timing.CurTime;
        }
        ent.Comp.NextStainTime = Timing.CurTime + ent.Comp.StainCooldown;
        UpdateVisuals(ent);
        OnStained(ent, stainSolution.Value);
    }

    protected virtual void OnStained(Entity<StainableComponent> ent, Entity<SolutionComponent> solution) { }

    private bool IsStainBlocked(Entity<StainableComponent> ent)
    {
        if (!_container.TryGetContainingContainer(ent.Owner, out var container) || !TryComp<InventoryComponent>(container.Owner, out var inv))
            return false;

        if (!_inventory.TryGetSlot(container.Owner, container.ID, out var slotDef, inv))
            return false;

        foreach (var slot in inv.Slots)
        {
            if (!_inventory.TryGetSlotEntity(container.Owner, slot.Name, out var slotEnt, inv))
                continue;

            if (TryComp<StainBlockerComponent>(slotEnt, out var blocker) && (blocker.BlockedSlots & slotDef.SlotFlags) != 0)
                return true;
        }

        return false;
    }

    private void SyncStainState(Entity<StainableComponent> ent, bool clearWrungWhenEmpty)
    {
        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out _, out var solution) ||
            solution.Volume <= FixedPoint2.Zero)
        {
            ClearStainState(ent.Comp, clearWrungWhenEmpty);
            return;
        }

        SyncStainFill(ent.Comp, solution);
    }

    private static void SyncStainFill(StainableComponent comp, Solution solution)
    {
        var max = solution.MaxVolume;
        comp.StainFill = max > FixedPoint2.Zero
            ? Math.Clamp((solution.Volume / max).Float(), 0f, 1f)
            : 0f;
    }

    private static void ClearStainState(StainableComponent comp, bool clearWrung)
    {
        comp.StainColor = null;
        comp.StainStartTime = TimeSpan.Zero;
        comp.StainFill = 0f;
        if (clearWrung)
            comp.WrungVolume = FixedPoint2.Zero;
    }

    public void UpdateVisuals(Entity<StainableComponent> ent)
    {
        _item.VisualsChanged(ent.Owner);
        Dirty(ent);

        if (TryComp<ClothingComponent>(ent.Owner, out var clothing))
            Dirty(ent.Owner, clothing);

        var app = EnsureComp<AppearanceComponent>(ent.Owner);
        var toggled = !_appearance.TryGetData(ent.Owner, StainVisuals.Toggle, out bool current, app) || !current;
        _appearance.SetData(ent.Owner, StainVisuals.Toggle, toggled, app);
        Dirty(ent.Owner, app);

        if (!_container.TryGetContainingContainer(ent.Owner, out var container))
            return;

        RaiseLocalEvent(container.Owner, new VisualsChangedEvent(GetNetEntity(ent.Owner), container.ID));

        if (TryComp<AppearanceComponent>(container.Owner, out var wearerApp))
        {
            _appearance.QueueUpdate(container.Owner, wearerApp);
            Dirty(container.Owner, wearerApp);
        }
    }

    private const string BucketSolutionName = "bucket";
    private const string WaterReagentId = "Water";
    private const float WaterWashFloorFraction = 0.10f;
    private static readonly FixedPoint2 BucketMinVolume = FixedPoint2.New(30);
    private static readonly FixedPoint2 CleanerMinVolume = FixedPoint2.New(5);
    private static readonly FixedPoint2 WaterUsePerStage = FixedPoint2.New(4);
    private static readonly SoundSpecifier WashSound = new SoundPathSpecifier("/Audio/Effects/Fluids/slosh.ogg");

    private void OnAfterInteract(Entity<StainableComponent> ent, ref AfterInteractEvent args)
    {
        if (!ent.Comp.CanBeStained || args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        if (!_hands.IsHolding(args.User, ent.Owner) || !HasStains(ent.Owner))
            return;

        if (!_solution.TryGetSolution(target, BucketSolutionName, out _, out var bucketSolution))
            return;

        args.Handled = true;
        if (!CanWashWith(bucketSolution))
        {
            _popup.PopupClient(Loc.GetString("stain-wash-fail"), args.User, args.User);
            return;
        }

        _audio.PlayPredicted(WashSound, target, args.User);

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, TimeSpan.FromSeconds(ent.Comp.WashDoAfterDuration), new WashStainDoAfterEvent(), ent.Owner, target: target, used: ent.Owner)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnWash(Entity<StainableComponent> ent, ref WashStainDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target)
            return;

        if (!_solution.TryGetSolution(target, BucketSolutionName, out var bucketSoln, out var bucketSolution)
            || !_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out var stainSoln, out var stainSolution)
            || stainSolution.Volume <= FixedPoint2.Zero)
        {
            return;
        }

        var cleanerAmount = GetCleanerAmount(bucketSolution);
        var hasCleaner = cleanerAmount > FixedPoint2.Zero;
        if (!CanWashWith(bucketSolution))
        {
            _popup.PopupClient(Loc.GetString("stain-wash-fail"), args.User, args.User);
            args.Handled = true;
            return;
        }

        var maxVolume = stainSoln.Value.Comp.Solution.MaxVolume;
        var stageFraction = hasCleaner ? ent.Comp.WashFractionPerStage : WaterWashFloorFraction;
        var stageVolume = FixedPoint2.Max(FixedPoint2.New(maxVolume.Float() * stageFraction), FixedPoint2.Zero);
        if (stageVolume <= FixedPoint2.Zero)
            stageVolume = stainSolution.Volume;

        var toRemove = FixedPoint2.Min(stageVolume, stainSolution.Volume);
        if (toRemove <= FixedPoint2.Zero)
            return;

        if (hasCleaner)
            WashWithCleaner(ent, args.User, bucketSoln.Value, stainSoln.Value, maxVolume, toRemove, cleanerAmount);
        else
            WashWithWater(ent, args.User, bucketSoln.Value, stainSoln.Value, maxVolume, toRemove);

        args.Handled = true;
    }

    private bool CanWashWith(Solution bucketSolution)
    {
        if (bucketSolution.Volume < BucketMinVolume)
            return false;

        var cleanerAmount = GetCleanerAmount(bucketSolution);
        if (cleanerAmount >= CleanerMinVolume)
            return true;

        return GetWaterAmount(bucketSolution) >= BucketMinVolume;
    }

    private void WashWithCleaner(Entity<StainableComponent> ent, EntityUid user, Entity<SolutionComponent> bucket, Entity<SolutionComponent> stain, FixedPoint2 maxVolume, FixedPoint2 toRemove, FixedPoint2 cleanerAmount)
    {
        // 5u cleaner cleans 100% contamination (5 stages x 20% = 1u per stage).
        var fractionOfMax = maxVolume > FixedPoint2.Zero ? toRemove / maxVolume : FixedPoint2.Zero;
        var cleanerNeeded = ent.Comp.CleanerPerFullClean * fractionOfMax;
        if (cleanerNeeded <= FixedPoint2.Zero)
            return;

        if (cleanerAmount < cleanerNeeded)
        {
            var scale = (cleanerAmount / cleanerNeeded).Float();
            toRemove = FixedPoint2.New(toRemove.Float() * scale);
            fractionOfMax = maxVolume > FixedPoint2.Zero ? toRemove / maxVolume : FixedPoint2.Zero;
            cleanerNeeded = ent.Comp.CleanerPerFullClean * fractionOfMax;
        }

        if (toRemove <= FixedPoint2.Zero || cleanerNeeded <= FixedPoint2.Zero)
            return;

        var removed = _solution.SplitSolution(stain, toRemove);
        _solution.TryAddSolution(bucket, removed);
        RemoveCleaner(bucket, FixedPoint2.Min(cleanerNeeded, cleanerAmount));

        SyncStainState(ent, clearWrungWhenEmpty: true);
        UpdateVisuals(ent);
        _popup.PopupClient(Loc.GetString("stain-wash-success"), user, user);
    }

    private void WashWithWater(Entity<StainableComponent> ent, EntityUid user, Entity<SolutionComponent> bucket, Entity<SolutionComponent> stain, FixedPoint2 maxVolume, FixedPoint2 toRemove)
    {
        var minRemaining = FixedPoint2.New(maxVolume.Float() * WaterWashFloorFraction);
        toRemove = FixedPoint2.Min(toRemove, FixedPoint2.Max(stain.Comp.Solution.Volume - minRemaining, FixedPoint2.Zero));
        if (toRemove <= FixedPoint2.Zero)
        {
            _popup.PopupClient(Loc.GetString("stain-wash-water-limit"), user, user);
            return;
        }

        var removed = _solution.SplitSolution(stain, toRemove);
        _solution.TryAddSolution(bucket, removed);
        _solution.RemoveReagent(bucket, WaterReagentId, FixedPoint2.Min(WaterUsePerStage, GetWaterAmount(bucket.Comp.Solution)));

        SyncStainState(ent, clearWrungWhenEmpty: true);
        UpdateVisuals(ent);
        _popup.PopupClient(Loc.GetString("stain-wash-partial"), user, user);
    }

    private static FixedPoint2 GetCleanerAmount(Solution solution)
    {
        FixedPoint2 amount = FixedPoint2.Zero;
        foreach (var content in solution.Contents)
        {
            if (IsCleanerReagent(content.Reagent.Prototype))
                amount += content.Quantity;
        }

        return amount;
    }

    private static FixedPoint2 GetWaterAmount(Solution solution)
    {
        FixedPoint2 amount = FixedPoint2.Zero;
        foreach (var content in solution.Contents)
        {
            if (content.Reagent.Prototype == WaterReagentId)
                amount += content.Quantity;
        }

        return amount;
    }

    private static bool IsCleanerReagent(string reagentId) => Array.IndexOf(CleaningReagents, reagentId) >= 0;

    private void RemoveCleaner(Entity<SolutionComponent> solution, FixedPoint2 amount)
    {
        var remaining = amount;
        foreach (var cleanerId in CleaningReagents)
        {
            if (remaining <= FixedPoint2.Zero)
                break;

            var inSolution = solution.Comp.Solution.GetTotalPrototypeQuantity(cleanerId);
            if (inSolution <= FixedPoint2.Zero)
                continue;

            var take = FixedPoint2.Min(remaining, inSolution);
            _solution.RemoveReagent(solution, cleanerId, take);
            remaining -= take;
        }
    }

    private void OnExamined(Entity<StainableComponent> ent, ref ExaminedEvent args)
    {
        if (!ent.Comp.CanBeStained || !args.IsInDetailsRange)
            return;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out _, out var sol) || sol.Volume <= FixedPoint2.Zero)
            return;

        var fill = sol.MaxVolume > FixedPoint2.Zero ? (sol.Volume / sol.MaxVolume).Float() : 0f;
        var key = fill switch
        {
            >= 0.75f => "stain-examine-heavy",
            >= 0.35f => "stain-examine-medium",
            _ => "stain-examine-light",
        };

        var color = ent.Comp.StainColor ?? sol.GetColor(_prototype);
        var hex = color.ToHexNoAlpha().TrimStart('#');
        args.PushMarkup(Loc.GetString("stain-examine-colored", ("color", hex), ("text", Loc.GetString(key))));
    }

    private void OnGetVerbs(Entity<StainableComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!ent.Comp.CanBeStained || !args.CanInteract || !args.CanAccess || args.Using != ent.Owner)
            return;

        if (!HasStains(ent.Owner))
            return;

        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("stain-verb-wring"),
            Icon = new SpriteSpecifier.Texture(new ("/Textures/Interface/VerbIcons/drop.svg.192dpi.png")),
            Act = () => _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.WringDoAfterDuration, new WringStainDoAfterEvent(), ent.Owner)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true
            })
        });
    }

    private void OnGetBucketWashVerb(Entity<RefillableSolutionComponent> ent, ref GetVerbsEvent<UtilityVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;

        if (!_solution.TryGetSolution(ent.Owner, BucketSolutionName, out _, out var bucketSolution))
            return;

        EntityUid? heldClothing = null;
        foreach (var held in _hands.EnumerateHeld(args.User))
        {
            if (TryComp<StainableComponent>(held, out _) && HasStains(held))
            {
                heldClothing = held;
                break;
            }
        }

        if (heldClothing == null)
            return;

        var user = args.User;
        var target = ent.Owner;
        var used = heldClothing.Value;
        args.Verbs.Add(new UtilityVerb
        {
            Text = Loc.GetString("stain-verb-wash"),
            Act = () =>
            {
                if (!_solution.TryGetSolution(target, BucketSolutionName, out _, out var currentBucketSolution) || !CanWashWith(currentBucketSolution))
                {
                    _popup.PopupClient(Loc.GetString("stain-wash-fail"), user, user);
                    return;
                }

                var duration = TryComp<StainableComponent>(used, out var stainComp) ? stainComp.WashDoAfterDuration : 4f;
                _audio.PlayPredicted(WashSound, target, user);
                _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(duration), new WashStainDoAfterEvent(), used, target: target, used: used)
                {
                    BreakOnMove = true,
                    BreakOnDamage = true,
                    NeedHand = true,
                });
            }
        });
    }

    private void OnWring(Entity<StainableComponent> ent, ref WringStainDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        var split = new Solution();
        var wrungAny = WringSingleItem(ent.Owner, split);

        if (TryComp<ToggleableClothingComponent>(ent.Owner, out var toggleable))
        {
            foreach (var attached in toggleable.ClothingUids.Keys)
            {
                wrungAny |= WringSingleItem(attached, split);
            }
        }

        if (!wrungAny || split.Volume <= FixedPoint2.Zero)
        {
            _popup.PopupClient(Loc.GetString("stain-wring-fail", ("item", Name(ent.Owner))), args.User, args.User);
            return;
        }

        var userTransform = Transform(args.User);
        var spillCoordinates = userTransform.Coordinates.Offset(userTransform.LocalRotation.GetCardinalDir().ToVec());
        if (_puddle.TrySpillAt(spillCoordinates, split, out _))
            _popup.PopupClient(Loc.GetString("stain-wring-success", ("item", Name(ent.Owner))), args.User, args.User);
    }
}






