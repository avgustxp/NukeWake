using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Damage;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._CMU14.ZLevels.Core;

/// <summary>
/// Warns players when they are being shot at from another z-level, either by a
/// projectile passing close to them or by actually taking a hit.
/// </summary>
public sealed partial class CMUZLevelIncomingFireSystem : EntitySystem
{
    private const float NearMissRadius = 1.25f;

    private static readonly TimeSpan WarningCooldown = TimeSpan.FromSeconds(5);

    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _nextWarning = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUZLevelViewerComponent, DamageChangedEvent>(OnViewerDamaged);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ProjectileComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var projectile, out var xform))
        {
            if (projectile.Shooter is not { } shooter ||
                !EntityManager.EntityExists(shooter) ||
                xform.MapUid is not { } projectileMap ||
                !TryComp<PhysicsComponent>(uid, out var body) ||
                body.LinearVelocity.LengthSquared() < 0.01f)
            {
                continue;
            }

            if (!TryGetIncomingDirection(shooter, projectileMap, out var fromAbove))
                continue;

            foreach (var viewer in _lookup.GetEntitiesInRange<CMUZLevelViewerComponent>(xform.Coordinates, NearMissRadius))
            {
                if (viewer.Owner == shooter)
                    continue;

                TryWarn(viewer.Owner, fromAbove, now);
            }
        }
    }

    private void OnViewerDamaged(Entity<CMUZLevelViewerComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased ||
            args.Origin is not { } origin ||
            origin == ent.Owner ||
            !TryGetIncomingDirection(origin, Transform(ent).MapUid, out var fromAbove))
        {
            return;
        }

        TryWarn(ent.Owner, fromAbove, _timing.CurTime);
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        _nextWarning.Remove(args.Entity);
    }

    private bool TryGetIncomingDirection(EntityUid origin, EntityUid? targetMap, out bool fromAbove)
    {
        fromAbove = false;

        if (targetMap is not { } targetMapUid)
            return false;

        var originMap = Transform(origin).MapUid;
        if (originMap is not { } originMapUid ||
            originMapUid == targetMapUid)
        {
            return false;
        }

        if (!TryComp<CMUZLevelMapComponent>(originMapUid, out var originZ) ||
            !TryComp<CMUZLevelMapComponent>(targetMapUid, out var targetZ) ||
            !originZ.NetworkUid.IsValid() ||
            originZ.NetworkUid != targetZ.NetworkUid)
        {
            return false;
        }

        var depth = originZ.Depth - targetZ.Depth;
        if (depth == 0)
            return false;

        fromAbove = depth > 0;
        return true;
    }

    private void TryWarn(EntityUid player, bool fromAbove, TimeSpan now)
    {
        if (_nextWarning.TryGetValue(player, out var nextWarning) &&
            now < nextWarning)
        {
            return;
        }

        _nextWarning[player] = now + WarningCooldown;

        var message = fromAbove
            ? "cmu-zlevel-incoming-fire-above"
            : "cmu-zlevel-incoming-fire-below";

        _popup.PopupEntity(Loc.GetString(message), player, player, PopupType.MediumCaution);
    }
}
