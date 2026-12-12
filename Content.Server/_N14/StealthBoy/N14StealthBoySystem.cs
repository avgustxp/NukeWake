using Content.Server._Forge.Species;
using Content.Server.Popups;
using Content.Server.PowerCell;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._N14.StealthBoy;

public sealed class N14StealthBoySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;
    [Dependency] private readonly PowerCellSystem _powerCell = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SpeciesUnlockSystem _unlocks = default!;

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

        if (!_powerCell.TryGetBatteryFromSlot(ent.Owner, out _, out var battery) ||
            battery.CurrentCharge <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("n14-stealth-boy-no-cell"), ent.Owner, user);
            _toggle.TryDeactivate(ent.Owner);
            return;
        }

        // The entire remaining cell charge is drained evenly over the runtime.
        ent.Comp.DrainPerSecond = battery.CurrentCharge / (float) ent.Comp.Duration.TotalSeconds;

        ent.Comp.AddedStealth = !HasComp<StealthComponent>(user);
        var stealth = EnsureComp<StealthComponent>(user);
        _stealth.SetEnabled(user, true, stealth);
        _stealth.SetVisibility(user, ent.Comp.Visibility, stealth);

        ent.Comp.Wearer = user;
        ent.Comp.User = user;
        ent.Comp.EndTime = _timing.CurTime + ent.Comp.Duration;

        if (ent.Comp.ActivateSound is { } sound)
            _audio.PlayPvs(sound, user);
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

            if (!toggle.Activated)
                continue;

            // Если устройство активировано, но его выкинули из инвентаря - выключаем
            if (stealthBoy.User is not { } user)
                continue;

            if (!Exists(user) || !IsItemInUserPossession(user, uid))
            {
                _toggle.TryDeactivate((uid, toggle));
                ClearStealth((uid, stealthBoy));
                continue;
            }

            // Drain the installed cell; an empty or removed cell switches the device off.
            if (stealthBoy.DrainPerSecond > 0f &&
                !_powerCell.TryUseCharge(uid, stealthBoy.DrainPerSecond * frameTime))
            {
                _toggle.TryDeactivate((uid, toggle));
                ClearStealth((uid, stealthBoy));
                continue;
            }

            TrackShadowUnlock((uid, stealthBoy), user, frameTime);
        }
    }

    /// <summary>
    ///     Accumulates cloaked time for Supermutants and reports it to the unlock system once per second.
    /// </summary>
    private void TrackShadowUnlock(Entity<N14StealthBoyComponent> ent, EntityUid user, float frameTime)
    {
        if (!TryComp<HumanoidAppearanceComponent>(user, out var appearance) ||
            appearance.Species.Id != "Supermutant")
        {
            return;
        }

        if (!TryComp<ActorComponent>(user, out var actor) || actor.PlayerSession == null)
            return;

        ent.Comp.PendingStealthTime += frameTime;
        if (ent.Comp.PendingStealthTime < 1f)
            return;

        _unlocks.AddStealthTime(actor.PlayerSession.UserId, ent.Comp.PendingStealthTime);
        ent.Comp.PendingStealthTime = 0f;
    }

    private void ClearStealth(Entity<N14StealthBoyComponent> ent)
    {
        // Flush any leftover cloaked time so short activations still count.
        if (ent.Comp.PendingStealthTime > 0f && ent.Comp.User is { } pendingUser)
        {
            if (TryComp<ActorComponent>(pendingUser, out var pendingActor) &&
                pendingActor.PlayerSession != null)
            {
                _unlocks.AddStealthTime(pendingActor.PlayerSession.UserId, ent.Comp.PendingStealthTime);
            }
        }

        var wearer = ent.Comp.Wearer;
        var addedStealth = ent.Comp.AddedStealth;

        ent.Comp.Wearer = null;
        ent.Comp.User = null;
        ent.Comp.EndTime = null;
        ent.Comp.AddedStealth = false;
        ent.Comp.DrainPerSecond = 0f;
        ent.Comp.PendingStealthTime = 0f;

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
