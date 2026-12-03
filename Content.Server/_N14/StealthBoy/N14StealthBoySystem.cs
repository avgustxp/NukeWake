using Content.Shared.Examine;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._N14.StealthBoy;

public sealed class N14StealthBoySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<N14StealthBoyComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<N14StealthBoyComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<N14StealthBoyComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnToggled(Entity<N14StealthBoyComponent> ent, ref ItemToggledEvent args)
    {
        if (!args.Activated)
        {
            ClearStealth(ent);
            return;
        }

        if (args.User is not { } user || !HasComp<MobStateComponent>(user))
        {
            // Only mobs can use the device; switch it back off instead of
            // leaving it active with no wearer.
            _toggle.TryDeactivate(ent.Owner);
            return;
        }

        // Проверяем, что устройство действительно находится у игрока (в руках, карманах, рюкзаке)
        if (!IsItemInUserPossession(user, ent.Owner))
        {
            _toggle.TryDeactivate(ent.Owner);
            return;
        }

        ent.Comp.AddedStealth = !HasComp<StealthComponent>(user);
        var stealth = EnsureComp<StealthComponent>(user);
        _stealth.SetEnabled(user, true, stealth);
        _stealth.SetVisibility(user, ent.Comp.Visibility, stealth);

        ent.Comp.Wearer = user;
        ent.Comp.User = user;
        ent.Comp.EndTime = _timing.CurTime + ent.Comp.Duration;
    }

    // Проверяет, является ли игрок родителем предмета (или родителем родителя для рюкзаков)
    private bool IsItemInUserPossession(EntityUid user, EntityUid item)
    {
        if (!Exists(item) || !HasComp<TransformComponent>(item))
            return false;

        var currentParent = _transformSystem.GetParentUid(item);

        // Проходим вверх по иерархии, пока не найдем игрока или не дойдем до корня
        while (currentParent.IsValid())
        {
            if (currentParent == user)
                return true;

            currentParent = _transformSystem.GetParentUid(currentParent);
        }

        return false;
    }

    private void OnExamined(Entity<N14StealthBoyComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || ent.Comp.EndTime is not { } endTime)
            return;

        var remaining = endTime - _timing.CurTime;
        if (remaining < TimeSpan.Zero)
            remaining = TimeSpan.Zero;

        args.PushMarkup(Loc.GetString(
            "n14-stealth-boy-examine-timer",
            ("minutes", (int) remaining.TotalMinutes),
            ("seconds", remaining.Seconds)));
    }

    private void OnShutdown(Entity<N14StealthBoyComponent> ent, ref ComponentShutdown args)
    {
        ClearStealth(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<N14StealthBoyComponent, ItemToggleComponent>();
        while (query.MoveNext(out var uid, out var stealthBoy, out var toggle))
        {
            // Если время действия истекло
            if (stealthBoy.EndTime is { } endTime && now >= endTime)
            {
                if (toggle.Activated)
                    _toggle.TryDeactivate((uid, toggle));
                else
                    ClearStealth((uid, stealthBoy));
                continue;
            }

            // Если устройство активировано, но его выкинули из инвентаря - выключаем
            if (toggle.Activated && stealthBoy.User is { } user)
            {
                if (!Exists(user) || !IsItemInUserPossession(user, uid))
                {
                    _toggle.TryDeactivate((uid, toggle));
                    ClearStealth((uid, stealthBoy));
                }
            }
        }
    }

    private void ClearStealth(Entity<N14StealthBoyComponent> ent)
    {
        var wearer = ent.Comp.Wearer;
        var addedStealth = ent.Comp.AddedStealth;

        ent.Comp.Wearer = null;
        ent.Comp.User = null;
        ent.Comp.EndTime = null;
        ent.Comp.AddedStealth = false;

        if (wearer is not { } target || !Exists(target) || TerminatingOrDeleted(target))
            return;

        // Проверяем, не наложен ли стелс другим устройством
        var others = EntityQueryEnumerator<N14StealthBoyComponent>();
        while (others.MoveNext(out var otherUid, out var other))
        {
            if (otherUid != ent.Owner && other.Wearer == target)
                return;
        }

        if (addedStealth)
            RemComp<StealthComponent>(target);
    }
}
