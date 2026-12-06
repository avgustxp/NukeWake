using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Execution;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Starlight.Execution;

/// <summary>
///     Handles gun executions started by the predicted verbs in <see cref="SharedExecutionSystem"/>.
/// </summary>
public sealed class GunExecutionSystem : EntitySystem
{
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly IComponentFactory _componentFactory = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedExecutionSystem _execution = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GunComponent, ExecutionDoAfterEvent>(OnExecutionDoAfterGun);
    }

    private void OnExecutionDoAfterGun(EntityUid uid, GunComponent component, ref ExecutionDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Used == null || args.Target == null)
            return;

        var attacker = args.User;
        var weapon = args.Used.Value;
        var victim = args.Target.Value;

        if (!_execution.CanBeExecutedWithGun(weapon, victim, attacker))
            return;

        var attemptEv = new AttemptShootEvent(attacker, null);
        RaiseLocalEvent(weapon, ref attemptEv);

        if (attemptEv.Cancelled)
        {
            if (attemptEv.Message != null)
                _popup.PopupClient(attemptEv.Message, weapon, attacker);
            args.Handled = true;
            return;
        }

        var fromCoordinates = Transform(attacker).Coordinates;
        var ev = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), fromCoordinates, attacker);
        RaiseLocalEvent(weapon, ev);

        if (ev.Ammo.Count <= 0)
        {
            _audio.PlayEntity(component.SoundEmpty, Filter.Pvs(weapon), weapon, true, AudioParams.Default);
            _popup.PopupEntity(Loc.GetString("execution-popup-gun-empty", ("weapon", weapon)), attacker, Filter.PvsExcept(attacker), true, PopupType.MediumCaution);
            _popup.PopupClient(Loc.GetString("execution-popup-gun-empty", ("weapon", weapon)), attacker, attacker, PopupType.MediumCaution);
            args.Handled = true;
            return;
        }

        DamageSpecifier damage = new();
        var ammoUid = ev.Ammo[0].Entity;

        switch (ev.Ammo[0].Shootable)
        {
            case CartridgeAmmoComponent cartridge:
            {
                var prototype = _prototypeManager.Index<EntityPrototype>(cartridge.Prototype);

                prototype.TryGetComponent<ProjectileComponent>(out var projectileA, _componentFactory);
                if (projectileA != null)
                    damage = projectileA.Damage;

                prototype.TryGetComponent<ProjectileSpreadComponent>(out var projectilespreaderA, _componentFactory);
                if (projectilespreaderA != null)
                    damage *= projectilespreaderA.Count;

                cartridge.Spent = true;
                if (ammoUid != null)
                {
                    _appearance.SetData(ammoUid.Value, AmmoVisuals.Spent, true);
                    Dirty(ammoUid.Value, cartridge);
                }

                break;
            }

            case AmmoComponent:
            {
                if (ammoUid != null)
                {
                    TryComp<ProjectileComponent>(ammoUid, out var projectileB);
                    if (projectileB != null)
                        damage = projectileB.Damage;
                    Del(ammoUid);
                }
                break;
            }

            case HitscanPrototype hitscan:
                if (hitscan.Damage != null)
                    damage = hitscan.Damage;
                break;

            default:
                break;
        }

        var execComp = CompOrNull<ExecutionComponent>(weapon);
        var damageMultiplier = execComp?.DamageMultiplier ?? 5f;
        TargetBodyPart? targetPart = null;
        if (TryComp<TargetingComponent>(attacker, out var targeting))
            targetPart = targeting.Target;

        if (damage.GetTotal() <= 0)
            damage = new DamageSpecifier(_prototypeManager.Index<DamageTypePrototype>("Piercing"), 20);

        _damageable.TryChangeDamage(victim, damage * damageMultiplier, true, origin: attacker, targetPart: targetPart);
        _audio.PlayEntity(component.SoundGunshot, Filter.Pvs(weapon), weapon, false, AudioParams.Default);

        var angle = _transform.GetWorldRotation(attacker);
        if (attacker != victim)
        {
            var fromMap = _transform.ToMapCoordinates(Transform(weapon).Coordinates);
            var toMap = _transform.ToMapCoordinates(Transform(victim).Coordinates);
            var diff = toMap.Position - fromMap.Position;
            if (diff.LengthSquared() > 0.001f)
                angle = diff.ToAngle();
        }

        var flash = new MuzzleFlashEvent(GetNetEntity(weapon), "MuzzleFlashEffect", angle);
        RaiseNetworkEvent(flash, Filter.Pvs(weapon, entityManager: EntityManager));

        var part = Loc.GetString($"body-part-{targetPart ?? TargetBodyPart.Head}");

        var internalMsg = attacker == victim
            ? execComp?.CompleteInternalSelfGunExecutionMessage ?? "execution-popup-self-gun-complete-internal"
            : execComp?.CompleteInternalGunExecutionMessage ?? "execution-popup-gun-complete-internal";
        var externalMsg = attacker == victim
            ? execComp?.CompleteExternalSelfGunExecutionMessage ?? "execution-popup-self-gun-complete-external"
            : execComp?.CompleteExternalGunExecutionMessage ?? "execution-popup-gun-complete-external";

        ShowExecutionInternalPopup(internalMsg, attacker, victim, weapon, attacker != victim, part);
        ShowExecutionExternalPopup(externalMsg, attacker, victim, weapon, part);
        args.Handled = true;
    }

    private void ShowExecutionInternalPopup(string locString, EntityUid attacker, EntityUid victim, EntityUid weapon, bool predict = true, string? part = null)
    {
        var loc = Loc.GetString(locString,
            ("attacker", Identity.Entity(attacker, EntityManager)),
            ("victim", Identity.Entity(victim, EntityManager)),
            ("weapon", weapon),
            ("part", part ?? Loc.GetString("body-part-Head")));
        if (predict)
            _popup.PopupClient(loc, attacker, attacker, PopupType.MediumCaution);
        else
            _popup.PopupEntity(loc, attacker, attacker, PopupType.MediumCaution);
    }

    private void ShowExecutionExternalPopup(string locString, EntityUid attacker, EntityUid victim, EntityUid weapon, string? part = null)
    {
        _popup.PopupEntity(
            Loc.GetString(locString,
                ("attacker", Identity.Entity(attacker, EntityManager)),
                ("victim", Identity.Entity(victim, EntityManager)),
                ("weapon", weapon),
                ("part", part ?? Loc.GetString("body-part-Head"))),
            attacker,
            Filter.PvsExcept(attacker),
            true,
            PopupType.MediumCaution);
    }
}
