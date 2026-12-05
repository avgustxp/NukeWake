using System;
using Content.Shared._Funkystation.Stains.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;

namespace Content.Shared._Funkystation.Stains.Systems;

public abstract partial class SharedStainSystem
{
    public bool CleanStains(Entity<StainableComponent?> item, FixedPoint2? amount = null)
    {
        var cleaned = Resolve(item.Owner, ref item.Comp, false) && CleanSingleItem((item.Owner, item.Comp), amount);

        ForEachAttachedStain(item.Owner, attached => cleaned |= CleanSingleItem(attached, amount));
        return cleaned;
    }

    public void CleanEquippedClothing(
        Entity<InventoryComponent?> wearer,
        FixedPoint2? amount = null,
        SlotFlags slots = SlotFlags.WITHOUT_POCKET)
    {
        if (!Resolve(wearer.Owner, ref wearer.Comp, false))
            return;

        var cleaned = new HashSet<EntityUid>();
        var enumerator = _inventory.GetSlotEnumerator((wearer.Owner, wearer.Comp), slots);
        while (enumerator.NextItem(out var item))
        {
            TryCleanItemOnce(item, amount, cleaned);
            ForEachAttachedStain(item, attached =>
            {
                if (cleaned.Add(attached.Owner))
                    CleanSingleItem(attached, amount);
            });
        }
    }

    public bool HasStains(Entity<StainableComponent?> item)
    {
        if (Resolve(item.Owner, ref item.Comp, false) && SingleItemHasStains((item.Owner, item.Comp)))
            return true;

        var found = false;
        ForEachAttachedStain(item.Owner, attached => found |= SingleItemHasStains(attached));
        return found;
    }

    private bool CleanSingleItem(Entity<StainableComponent> item, FixedPoint2? amount)
    {
        if (amount is { } cleanAmount && cleanAmount <= FixedPoint2.Zero)
            return false;

        if (!_solution.TryGetSolution(item.Owner, item.Comp.SolutionName, out var solution, out var contents) ||
            contents.Volume <= FixedPoint2.Zero)
        {
            return false;
        }

        if (amount is { } quantity)
            _solution.SplitSolution(solution.Value, quantity);
        else
            _solution.RemoveAllSolution(solution.Value);

        SyncStainState(item, clearWrungWhenEmpty: true);
        UpdateVisuals(item);
        return true;
    }

    private bool SingleItemHasStains(Entity<StainableComponent> item)
    {
        if (!item.Comp.CanBeStained)
            return false;

        return _solution.TryGetSolution(item.Owner, item.Comp.SolutionName, out _, out var solution) &&
               solution.Volume > FixedPoint2.Zero;
    }

    private bool WringSingleItem(EntityUid item, Solution output)
    {
        if (!TryComp<StainableComponent>(item, out var stain) ||
            !_solution.TryGetSolution(item, stain.SolutionName, out var solutionEntity, out var solution) ||
            solution.Volume <= FixedPoint2.Zero)
        {
            return false;
        }

        var maxWrung = FixedPoint2.New(solutionEntity.Value.Comp.Solution.MaxVolume.Float() * stain.MaxWringFraction);
        var remainingAllowance = FixedPoint2.Max(maxWrung - stain.WrungVolume, FixedPoint2.Zero);
        var toTake = FixedPoint2.Min(remainingAllowance, solution.Volume);
        if (toTake <= FixedPoint2.Zero)
            return false;

        var split = _solution.SplitSolution(solutionEntity.Value, toTake);
        stain.WrungVolume += toTake;
        output.AddSolution(split, _prototype);

        SyncStainState((item, stain), clearWrungWhenEmpty: true);
        UpdateVisuals((item, stain));
        return true;
    }

    private void TryCleanItemOnce(EntityUid item, FixedPoint2? amount, HashSet<EntityUid> cleaned)
    {
        if (!cleaned.Add(item) || !TryComp<StainableComponent>(item, out var stain))
            return;

        CleanSingleItem((item, stain), amount);
    }

    private void ForEachAttachedStain(EntityUid item, Action<Entity<StainableComponent>> action)
    {
        if (!TryComp<ToggleableClothingComponent>(item, out var toggleable))
            return;

        foreach (var attached in toggleable.ClothingUids.Keys)
        {
            if (TryComp<StainableComponent>(attached, out var stain))
                action((attached, stain));
        }
    }

    protected virtual void OnStainSolutionChanged(Entity<StainableComponent> ent, Entity<SolutionComponent> solution) { }
}
