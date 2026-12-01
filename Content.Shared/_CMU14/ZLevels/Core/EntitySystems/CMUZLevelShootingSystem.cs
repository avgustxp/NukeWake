using System.Numerics;
using Content.Shared._CMU14.Input;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._CMU14.ZLevels.Core.EntitySystems;

public sealed partial class CMUZLevelShootingSystem : EntitySystem
{
    private const float CrossZShotRange = 4f;

    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GunComponent, ItemUnwieldedEvent>(OnGunUnwielded);
        SubscribeLocalEvent<CMUZLevelViewerComponent, CMUZLevelLookUpEnabledEvent>(OnLookUpEnabled);

        CommandBinds.Builder
            .Bind(CMUKeyFunctions.CMUToggleShootDownZLevel,
                InputCmdHandler.FromDelegate(session =>
                    {
                        if (session?.AttachedEntity is { } user)
                            ToggleShootDown(user);
                    },
                    handle: false))
            .Register<CMUZLevelShootingSystem>();

        SubscribeAllEvent<CMUZLevelSetAimDownEvent>(OnSetAimDown);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<CMUZLevelShootingSystem>();
    }

    private void OnSetAimDown(CMUZLevelSetAimDownEvent ev, EntitySessionEventArgs args)
    {
        if (_timing.ApplyingState ||
            args.SenderSession.AttachedEntity is not { } user)
        {
            return;
        }

        SetAimDown(user, ev.AimDown);
    }

    private void OnLookUpEnabled(Entity<CMUZLevelViewerComponent> ent, ref CMUZLevelLookUpEnabledEvent args)
    {
        TryDisableShootDown(ent);
    }

    public bool IsAimingDown(EntityUid user)
    {
        return TryComp<CMUZLevelShooterComponent>(user, out var shooter) && shooter.AimDown;
    }

    public void SetAimDown(EntityUid user, bool enabled)
    {
        if (!TryComp<CMUZLevelShooterComponent>(user, out var shooter))
        {
            if (!enabled)
                return;

            shooter = EnsureComp<CMUZLevelShooterComponent>(user);
        }

        if (shooter.AimDown == enabled)
            return;

        shooter.AimDown = enabled;
        DirtyField(user, shooter, nameof(CMUZLevelShooterComponent.AimDown));
    }

    // The client needs the same answer the server will get, wield check included.
    public int GetShotOffset(EntityUid shooter)
    {
        return GetRequestedShotOffset(shooter, requireReadyGunForLookUp: true);
    }

    private void OnGunUnwielded(Entity<GunComponent> ent, ref ItemUnwieldedEvent args)
    {
        if (args.User is not { } user)
            return;

        if (TryDisableShootDown(user) &&
            !args.Force)
        {
            PopupSelf(user, "cmu-zlevel-shoot-down-disabled-unwield");
        }

    }

    private void ToggleShootDown(EntityUid user)
    {
        if (!TryGetReadyGun(user, "cmu-zlevel-shoot-down-no-gun", "cmu-zlevel-shoot-down-requires-wield"))
            return;

        var shooter = EnsureComp<CMUZLevelShooterComponent>(user);
        shooter.ShootDown = !shooter.ShootDown;
        DirtyField(user, shooter, nameof(CMUZLevelShooterComponent.ShootDown));

        if (shooter.ShootDown)
            _zLevels.TryDisableLookUp(user);

        var message = shooter.ShootDown
            ? "cmu-zlevel-shoot-down-enabled"
            : "cmu-zlevel-shoot-down-disabled";

        PopupSelf(user, message);
    }

    private bool TryGetReadyGun(EntityUid user, string noGunMessage, string requiresWieldMessage)
    {
        if (!TryGetGun(user, out var gunUid))
        {
            PopupSelf(user, noGunMessage);
            return false;
        }

        if (!IsReadyGun(gunUid))
        {
            PopupSelf(user, requiresWieldMessage);
            return false;
        }

        return true;
    }

    private bool HasReadyGun(EntityUid user)
    {
        return TryGetGun(user, out var gunUid) && IsReadyGun(gunUid);
    }

    private bool TryGetGun(EntityUid user, out EntityUid gunUid)
    {
        return _gun.TryGetGun(user, out gunUid, out _);
    }

    private bool IsReadyGun(EntityUid gunUid)
    {
        return !TryComp<WieldableComponent>(gunUid, out var wieldable) || wieldable.Wielded;
    }

    private bool TryDisableShootDown(EntityUid user)
    {
        if (!TryComp<CMUZLevelShooterComponent>(user, out var shooter) ||
            !shooter.ShootDown)
        {
            return false;
        }

        shooter.ShootDown = false;
        DirtyField(user, shooter, nameof(CMUZLevelShooterComponent.ShootDown));
        return true;
    }

    public bool TryGetProjectileVisualOffset(
        EntityUid shooter,
        MapCoordinates sourceFromCoordinates,
        MapCoordinates projectileFromCoordinates,
        out Vector2 visualOffset,
        bool requireReadyGunForLookUp = false)
    {
        visualOffset = default;

        var offset = GetRequestedShotOffset(shooter, requireReadyGunForLookUp);
        if (offset == 0)
            return false;

        if (sourceFromCoordinates.MapId == MapId.Nullspace ||
            projectileFromCoordinates.MapId == MapId.Nullspace)
        {
            return false;
        }

        // Keep the projectile physics on the opening path, but shift its sprite to
        // the barrel position in the compensated Z render pass.
        visualOffset = sourceFromCoordinates.Position - GetCrossZRenderOffset(offset) - projectileFromCoordinates.Position;
        return visualOffset.LengthSquared() > 0.001f;
    }

    public void ApplyProjectileVisualOffset(List<EntityUid>? projectiles, Vector2 visualOffset)
    {
        if (projectiles == null ||
            visualOffset.LengthSquared() <= 0.001f)
        {
            return;
        }

        foreach (var projectile in projectiles)
        {
            ApplyProjectileVisualOffset(projectile, visualOffset);
        }
    }

    public void ApplyProjectileVisualOffset(EntityUid projectile, Vector2 visualOffset)
    {
        if (visualOffset.LengthSquared() <= 0.001f)
            return;

        // Do not dirty server-owned entities during client prediction. Server state
        // will add the synced visual offset when the shot is confirmed.
        if (_timing.InPrediction && !IsClientSide(projectile))
        {
            if (!TryComp<CMUZLevelPredictedProjectileVisualOffsetComponent>(projectile, out var predictedVisual))
            {
                predictedVisual = new CMUZLevelPredictedProjectileVisualOffsetComponent
                {
                    Offset = visualOffset,
                };

                AddComp(projectile, predictedVisual);
                return;
            }

            predictedVisual.Offset = visualOffset;
            return;
        }

        if (!TryComp<CMUZLevelProjectileVisualOffsetComponent>(projectile, out var visual))
        {
            visual = new CMUZLevelProjectileVisualOffsetComponent
            {
                Offset = visualOffset,
            };

            AddComp(projectile, visual);
            Dirty(projectile, visual);
            return;
        }

        visual.Offset = visualOffset;
        Dirty(projectile, visual);
    }

    public bool TryAdjustShotCoordinates(
        EntityUid shooter,
        EntityCoordinates fromCoordinates,
        EntityCoordinates toCoordinates,
        out EntityCoordinates adjustedFromCoordinates,
        out EntityCoordinates adjustedToCoordinates)
    {
        adjustedFromCoordinates = fromCoordinates;
        adjustedToCoordinates = toCoordinates;

        var offset = GetRequestedShotOffset(shooter, requireReadyGunForLookUp: true);
        if (offset == 0)
            return true;

        var shooterMap = Transform(shooter).MapUid;
        if (shooterMap == null ||
            !_zLevels.TryMapOffset(shooterMap.Value, offset, out var targetMap, out var map))
        {
            PopupSelf(shooter, offset > 0
                ? "cmu-zlevel-shoot-up-no-level"
                : "cmu-zlevel-shoot-down-no-level");
            return false;
        }

        var fromMap = _transform.ToMapCoordinates(fromCoordinates);
        var toMap = _transform.ToMapCoordinates(toCoordinates);
        var clampedTo = ClampCrossZShotTarget(fromMap.Position, toMap.Position);
        if (!_zLevels.TryFindZShotOpening(shooterMap.Value, targetMap.Value, offset, fromMap.Position, clampedTo, out var opening))
        {
            PopupSelf(shooter, offset > 0
                ? "cmu-zlevel-shoot-up-blocked-floor"
                : "cmu-zlevel-shoot-down-blocked-floor");
            return false;
        }

        var renderOffset = GetCrossZRenderOffset(offset);
        GetCrossZProjectilePath(opening, clampedTo, renderOffset, out var projectileFrom, out var projectileTo);

        adjustedFromCoordinates = _transform.ToCoordinates(new MapCoordinates(projectileFrom, map.MapId));
        adjustedToCoordinates = _transform.ToCoordinates(new MapCoordinates(projectileTo, map.MapId));
        return true;
    }

    public bool TryAdjustShotMapCoordinates(
        EntityUid shooter,
        MapCoordinates fromCoordinates,
        MapCoordinates toCoordinates,
        out MapCoordinates adjustedFromCoordinates,
        out MapCoordinates adjustedToCoordinates)
    {
        adjustedFromCoordinates = fromCoordinates;
        adjustedToCoordinates = toCoordinates;

        var offset = GetRequestedShotOffset(shooter);
        if (offset == 0)
            return true;

        var shooterMap = Transform(shooter).MapUid;
        if (shooterMap == null ||
            !_zLevels.TryMapOffset(shooterMap.Value, offset, out var targetMap, out var map))
        {
            PopupSelf(shooter, offset > 0
                ? "cmu-zlevel-shoot-up-no-level"
                : "cmu-zlevel-shoot-down-no-level");
            return false;
        }

        var clampedTo = ClampCrossZShotTarget(fromCoordinates.Position, toCoordinates.Position);
        if (!_zLevels.TryFindZShotOpening(shooterMap.Value, targetMap.Value, offset, fromCoordinates.Position, clampedTo, out var opening))
        {
            PopupSelf(shooter, offset > 0
                ? "cmu-zlevel-shoot-up-blocked-floor"
                : "cmu-zlevel-shoot-down-blocked-floor");
            return false;
        }

        var renderOffset = GetCrossZRenderOffset(offset);
        GetCrossZProjectilePath(opening, clampedTo, renderOffset, out var projectileFrom, out var projectileTo);

        adjustedFromCoordinates = new MapCoordinates(projectileFrom, map.MapId);
        adjustedToCoordinates = new MapCoordinates(projectileTo, map.MapId);
        return true;
    }

    /// <summary>
    /// Builds the projectile path for a cross-Z shot. The projectile starts at the opening
    /// between the levels instead of at the shooter, so it cannot immediately collide with
    /// the floor/ceiling geometry next to the hole and actually reaches entities below.
    /// </summary>
    private static void GetCrossZProjectilePath(
        Vector2 opening,
        Vector2 clampedTo,
        Vector2 renderOffset,
        out Vector2 projectileFrom,
        out Vector2 projectileTo)
    {
        projectileFrom = opening - renderOffset;
        var target = clampedTo - renderOffset;
        var direction = target - projectileFrom;

        if (direction.LengthSquared() <= 0.001f)
        {
            projectileTo = target;
            return;
        }

        var distance = Math.Max(1f, direction.Length());
        projectileTo = projectileFrom + Vector2.Normalize(direction) * distance;
    }

    private static Vector2 GetCrossZRenderOffset(int offset)
    {
        return new Vector2(0f, CMUSharedZLevelsSystem.ZLevelVisualOffset * offset);
    }

    private static Vector2 ClampCrossZShotTarget(Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var distance = delta.Length();

        if (distance <= CrossZShotRange || distance <= 0.001f)
            return to;

        return from + delta / distance * CrossZShotRange;
    }

    private void PopupSelf(EntityUid user, string message)
    {
        _popup.PopupClient(Loc.GetString(message), user, user, PopupType.SmallCaution);
    }

    private int GetRequestedShotOffset(EntityUid shooter, bool requireReadyGunForLookUp = false)
    {
        TryComp<CMUZLevelShooterComponent>(shooter, out var shooterComp);
        if (shooterComp is { ShootDown: true })
            return -1;

        if (TryComp<CMUZLevelViewerComponent>(shooter, out var viewer) &&
            viewer.LookUp &&
            (!requireReadyGunForLookUp || HasReadyGun(shooter)))
        {
            return 1;
        }

        if (shooterComp is { AimDown: true } &&
            (!requireReadyGunForLookUp || HasReadyGun(shooter)))
        {
            return -1;
        }

        return 0;
    }
}

[Serializable, NetSerializable]
public sealed class CMUZLevelSetAimDownEvent(bool aimDown) : EntityEventArgs
{
    public readonly bool AimDown = aimDown;
}
