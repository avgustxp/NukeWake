using System.Numerics;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Chasm;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Throwing;
using JetBrains.Annotations;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Shared._CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    public const int MaxZLevelsBelowRendering = 8;

    private const float ZGravityForce = 9.8f;
    private const float ZVelocityLimit = 20.0f;
    protected const float MinActiveZVelocity = 0.05f;

    /// <summary>
    /// The maximum height at which a player will automatically climb higher when stepping on a highground entity.
    /// </summary>
    private const float MaxStepHeight = 0.5f;
    private const float StickyMoveSnapUpTransitionHeight = 0.95f;
    private const float MoveGroundSnapSweepStep = 0.125f;
    private const int MaxMoveGroundSnapSweepSamples = 8;

    /// <summary>
    /// How far past a tile edge high ground is allowed to support an entity.
    /// Ramp highground only uses this past its top edge; flat highground uses it on every edge.
    /// </summary>
    private const float HighGroundEdgeSupport = 0.35f;

    /// <summary>
    /// The minimum speed required to trigger LandEvent events.
    /// </summary>
    private const float ImpactVelocityLimit = 4.0f;

    private EntityQuery<CMUZLevelHighGroundComponent> _highgroundQuery;
    private readonly HashSet<EntityUid> _moveSnapSuppressed = new();
    private readonly List<EntityUid> _zMovementBuffer = new();

    private void InitMovement()
    {
        _highgroundQuery = GetEntityQuery<CMUZLevelHighGroundComponent>();

        SubscribeLocalEvent<DamageableComponent, CMUZLevelHitEvent>(OnFallDamage);
        SubscribeLocalEvent<PhysicsComponent, CMUZLevelHitEvent>(OnFallAreaImpact);
    }

    protected void OnZPhysicsMoveGroundSnap(Entity<CMUZPhysicsComponent> ent, ref MoveEvent args)
    {
        if (_moveSnapSuppressed.Contains(ent.Owner))
            return;

        if (!ShouldProcessMoveGroundSnap(_net.IsClient, _timing.ApplyingState))
            return;

        var oldVelocity = ent.Comp.Velocity;
        var oldHeight = ent.Comp.LocalPosition;
        Entity<CMUZPhysicsComponent?> nullableEnt = (ent.Owner, ent.Comp);
        var distanceToGround = DistanceToGround(nullableEnt, out var stickyGround);

        if (TryGetSweptStickyMoveGroundSnapDistance(ent, args, distanceToGround, stickyGround, out var sweptDistance))
        {
            distanceToGround = sweptDistance;
            stickyGround = true;
        }

        var groundSnapDistance = GetMoveGroundSnapDistance(distanceToGround, stickyGround);

        if (MathF.Abs(groundSnapDistance) <= 0.001f)
            return;

        ent.Comp.LocalPosition -= groundSnapDistance;
        if (stickyGround)
            ent.Comp.Velocity = 0f;

        if (ShouldProcessImmediateMoveSnapZLevelTransition(_net.IsClient, ent.Comp.LocalPosition, stickyGround))
        {
            if (ShouldAdvanceStickyMoveSnapToUpperBoundary(ent.Comp.LocalPosition, stickyGround))
                ent.Comp.LocalPosition = 1f;

            TryProcessZLevelBoundary(ent.Owner, ent.Comp, stickyGround);
        }

        DirtyZPhysics(ent.Owner, ent.Comp, oldVelocity, oldHeight);
        WakeZPhysics(nullableEnt);
    }

    private void OnFallDamage(Entity<DamageableComponent> ent, ref CMUZLevelHitEvent args)
    {
        if (!IsWearingPowerArmor(ent.Owner))
        {
            var knockdownTime = MathF.Min(args.ImpactPower * 0.25f, 5f);
            _stun.TryKnockdown(ent.Owner, TimeSpan.FromSeconds(knockdownTime), true);
        }

        var damageType = _proto.Index<DamageTypePrototype>("Blunt");
        var damageAmount = MathF.Pow(args.ImpactPower, 2);

        _damage.TryChangeDamage(ent.Owner, new DamageSpecifier(damageType, damageAmount));
    }

    private bool IsWearingPowerArmor(EntityUid uid)
    {
        if (!_inventory.TryGetContainerSlotEnumerator(uid, out var slots))
            return false;

        while (slots.NextItem(out var item))
        {
            if (MetaData(item).EntityPrototype?.ID.Contains("PowerArmor", StringComparison.OrdinalIgnoreCase) == true)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Cause AoE damage in impact point
    /// </summary>
    private void OnFallAreaImpact(Entity<PhysicsComponent> ent, ref CMUZLevelHitEvent args)
    {
        var entitiesAround = _lookup.GetEntitiesInRange(ent, 0.25f, LookupFlags.Uncontained);

        foreach (var victim in entitiesAround)
        {
            if (victim == ent.Owner)
                continue;

            var knockdownTime = MathF.Min(args.ImpactPower * ent.Comp.Mass * 0.1f, 10f);
            _stun.TryKnockdown(victim, TimeSpan.FromSeconds(knockdownTime), true);

            var damageType = _proto.Index<DamageTypePrototype>("Blunt");
            var damageAmount = args.ImpactPower * ent.Comp.Mass * 0.25f;

            _damage.TryChangeDamage(victim, new DamageSpecifier(damageType, damageAmount));
        }
    }



    protected void UpdateZMovement(float frameTime)
    {
        using var profile = Prof.Group("CMU Z Movement");

        // Buffer the matches first: processing an entity may remove components (e.g. CMUZFallingComponent) or move
        // it to another map, which must not happen while the query enumerator is still active.
        _zMovementBuffer.Clear();
        var query = EntityQueryEnumerator<CMUZPhysicsComponent, CMUZFallingComponent, TransformComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out _, out _, out _, out _))
        {
            _zMovementBuffer.Add(uid);
        }

        foreach (var uid in _zMovementBuffer)
        {
            if (!TryComp<CMUZPhysicsComponent>(uid, out var zPhys) ||
                !HasComp<CMUZFallingComponent>(uid) ||
                !TryComp<TransformComponent>(uid, out var xform) ||
                !TryComp<PhysicsComponent>(uid, out var physics))
            {
                continue;
            }

            if (xform.ParentUid != xform.MapUid &&
                xform.GridUid != xform.ParentUid)
            {
                StopZMovement(uid, zPhys);
                continue;
            }

            if (!_zMapQuery.HasComp(xform.MapUid))
            {
                StopZMovement(uid, zPhys);
                continue;
            }

            var oldVelocity = zPhys.Velocity;
            var oldHeight = zPhys.LocalPosition;

            var distanceToGround = DistanceToGround((uid, zPhys), out var stickyGround);
            var missingGround = !stickyGround && distanceToGround > MaxStepHeight;

            //Gravity force application. Also applies while there is no ground
            //below the entity, so that stepping into an empty tile always falls.
            if (physics.BodyStatus == BodyStatus.OnGround || zPhys.Velocity > 0 || missingGround)
                zPhys.Velocity -= ZGravityForce * frameTime;

            //Movement application
            zPhys.LocalPosition += zPhys.Velocity * frameTime;

            distanceToGround = DistanceToGround((uid, zPhys), out stickyGround);
            var hasGroundContact = ShouldTreatAsGroundContact(distanceToGround, stickyGround);
            var groundSnapDistance = GetGroundSnapDistance(distanceToGround, stickyGround);

            if (hasGroundContact &&
                physics.BodyStatus != BodyStatus.OnGround)
            {
                _physics.SetBodyStatus(uid, physics, BodyStatus.OnGround);
            }

            if (hasGroundContact)
            {
                zPhys.LocalPosition -= groundSnapDistance;
                if (stickyGround)
                {
                    zPhys.Velocity = 0;
                }
            }

            if (hasGroundContact) //Theres a ground
            {
                if (MathF.Abs(zPhys.Velocity) >= ImpactVelocityLimit)
                {
                    RaiseLocalEvent(uid, new CMUZLevelHitEvent(MathF.Abs(zPhys.Velocity)));
                    var land = new LandEvent(null, true);
                    RaiseLocalEvent(uid, ref land);
                }

                zPhys.Velocity = -zPhys.Velocity * zPhys.Bounciness;

                if (MathF.Abs(zPhys.Velocity) <= MinActiveZVelocity)
                {
                    zPhys.Velocity = 0;
                    if (zPhys.LocalPosition >= 0f && zPhys.LocalPosition < 1f)
                    {
                        DirtyZPhysics(uid, zPhys, oldVelocity, oldHeight);
                        if (!stickyGround && MathF.Abs(zPhys.LocalPosition) <= MinActiveZVelocity)
                            RemComp<CMUZFallingComponent>(uid);

                        continue;
                    }
                }
            }

            TryProcessZLevelBoundary(uid, zPhys, stickyGround);

            if (Math.Abs(zPhys.Velocity) > ZVelocityLimit)
                zPhys.Velocity = MathF.Sign(zPhys.Velocity) * ZVelocityLimit;

            DirtyZPhysics(uid, zPhys, oldVelocity, oldHeight);
        }
    }

    private void StopZMovement(EntityUid uid, CMUZPhysicsComponent zPhys)
    {
        var oldVelocity = zPhys.Velocity;
        var oldHeight = zPhys.LocalPosition;

        zPhys.Velocity = 0;
        zPhys.LocalPosition = 0;
        DirtyZPhysics(uid, zPhys, oldVelocity, oldHeight);
        RemComp<CMUZFallingComponent>(uid);
    }

    private static bool ShouldSnapToGround(float distanceToGround, bool stickyGround)
    {
        if (stickyGround)
            return true;

        return distanceToGround >= -MaxStepHeight && distanceToGround <= GroundSnapDistance;
    }

    private static bool ShouldTreatAsGroundContact(float distanceToGround, bool stickyGround)
    {
        return ShouldSnapToGround(distanceToGround, stickyGround);
    }

    private static float GetGroundSnapDistance(float distanceToGround, bool stickyGround)
    {
        if (!ShouldSnapToGround(distanceToGround, stickyGround))
            return 0f;

        return distanceToGround;
    }

    private static float GetMoveGroundSnapDistance(float distanceToGround, bool stickyGround)
    {
        return GetGroundSnapDistance(distanceToGround, stickyGround);
    }

    private static bool ShouldProcessMoveGroundSnap(bool isClient, bool applyingState)
    {
        return !isClient || !applyingState;
    }

    private static bool ShouldProcessMoveSnapZLevelTransition(float localPosition, bool stickyGround)
    {
        return stickyGround && (localPosition < 0f ||
            localPosition >= StickyMoveSnapUpTransitionHeight);
    }

    private static bool ShouldAdvanceStickyMoveSnapToUpperBoundary(float localPosition, bool stickyGround)
    {
        return stickyGround &&
            localPosition >= StickyMoveSnapUpTransitionHeight &&
            localPosition < 1f;
    }

    private static bool ShouldProcessImmediateMoveSnapZLevelTransition(
        bool isClient,
        float localPosition,
        bool stickyGround)
    {
        if (!stickyGround)
            return false;

        if (isClient)
            return localPosition >= StickyMoveSnapUpTransitionHeight;

        return ShouldProcessMoveSnapZLevelTransition(localPosition, stickyGround);
    }

    private static bool ShouldUseStickyGround(
        bool isCurrentTile,
        float velocity,
        CMUZLevelHighGroundComponent heightComp)
    {
        return velocity <= 0.01f &&
            velocity > -4f &&
            heightComp.Stick;
    }

    private static bool ShouldUseSweptStickyHighGround(
        CMUZLevelHighGroundComponent heightComp,
        float oldT,
        float newT,
        float velocity)
    {
        if (!heightComp.Stick ||
            velocity > 0.01f ||
            velocity <= -4f ||
            heightComp.HeightCurve.Count <= 1)
        {
            return false;
        }

        var first = heightComp.HeightCurve[0];
        var last = heightComp.HeightCurve[^1];

        if (first > last + 0.01f)
            return newT < oldT;

        if (last > first + 0.01f)
            return newT > oldT;

        return false;
    }

    private static bool ShouldUseSweptStickyMoveSnap(float candidateSnappedLocalPosition, float bestSnappedLocalPosition)
    {
        return candidateSnappedLocalPosition >= StickyMoveSnapUpTransitionHeight &&
            candidateSnappedLocalPosition > bestSnappedLocalPosition + 0.001f;
    }

    private static bool ShouldReplaceHighGroundCandidate(
        bool isCurrentTile,
        float score,
        bool found,
        bool bestIsCurrentTile,
        float bestScore)
    {
        if (!found)
            return true;

        if (isCurrentTile != bestIsCurrentTile)
            return isCurrentTile;

        return score < bestScore;
    }

    private void DirtyZPhysics(EntityUid uid, CMUZPhysicsComponent zPhys, float oldVelocity, float oldHeight)
    {
        if (Math.Abs(oldVelocity - zPhys.Velocity) > 0.01f)
            DirtyField(uid, zPhys, nameof(CMUZPhysicsComponent.Velocity));

        if (Math.Abs(oldHeight - zPhys.LocalPosition) > 0.01f)
            DirtyField(uid, zPhys, nameof(CMUZPhysicsComponent.LocalPosition));
    }

    protected virtual bool CanProcessZLevelTransition(EntityUid ent, int offset)
    {
        return true;
    }

    [PublicAPI]
    public virtual void WakeZPhysics(Entity<CMUZPhysicsComponent?> ent)
    {
    }

    /// <summary>
    /// Returns the distance to the floor. Returns <see cref="maxFloors"/> if the distance is too great.
    /// </summary>
    /// <param name="target">The entity, the distance to the floor which we calculate</param>
    /// <param name="stickyGround">true in situations where the entity smoothly descends along a sticky diagonal descent like a staircase</param>
    /// <param name="maxFloors">How many z-levels down are we prepared to check? The default is 1, since in most cases we don't need to check more than that.</param>
    /// <returns></returns>
    public float DistanceToGround(Entity<CMUZPhysicsComponent?> target, out bool stickyGround, int maxFloors = 1)
    {
        stickyGround = false;
        if (!Resolve(target, ref target.Comp, false))
            return 0; //maybe in future: simpler distance calculation for entities without zPhysComp?

        var xform = Transform(target);
        if (!_zMapQuery.TryComp(xform.MapUid, out var zMapComp))
            return 0;

        if (!TryGetZLevelGrid(xform.MapUid.Value, xform.GridUid, out var mapGrid))
            return 0;

        var worldPos = _transform.GetWorldPosition(target);

        //Select current map by default
        Entity<CMUZLevelMapComponent> checkingMap = (xform.MapUid.Value, zMapComp);
        MapGridComponent checkingGrid = mapGrid;

        for (var floor = 0; floor <= maxFloors; floor++)
        {
            if (floor != 0) //Select map below
            {
                if (!TryMapDown((checkingMap.Owner, checkingMap.Comp), out var tempCheckingMap))
                    break;

                checkingMap = tempCheckingMap.Value;
                if (!TryGetZLevelGrid(checkingMap.Owner, null, out var tempCheckingGrid))
                    continue;

                checkingGrid = tempCheckingGrid;
            }

            var checkingTile = _map.WorldToTile(checkingMap, checkingGrid, worldPos);

            if (TryGetHighGroundDistance(target, checkingMap, checkingGrid, checkingTile, worldPos, floor, out var highGroundDistance, ref stickyGround))
                return highGroundDistance;

            //No ZEntities found, check floor tiles
            if (_map.TryGetTileRef(checkingMap, checkingGrid, checkingTile, out var tileRef) &&
                !tileRef.Tile.IsEmpty)
                return target.Comp.LocalPosition + floor;
        }

        return maxFloors;
    }

    /// <summary>
    /// Resolves the grid that stores tiles for a z-level map.
    /// A z-level map may either be a grid-map (MapGrid on the map entity itself)
    /// or a regular map with a separate grid child.
    /// </summary>
    [PublicAPI]
    public bool TryGetZLevelGrid(EntityUid mapUid, EntityUid? preferredGridUid, out MapGridComponent grid)
        => TryGetZLevelGrid(mapUid, preferredGridUid, out _, out grid);

    /// <summary>
    /// Resolves the grid entity and component that store tiles for a z-level map.
    /// </summary>
    [PublicAPI]
    public bool TryGetZLevelGrid(
        EntityUid mapUid,
        EntityUid? preferredGridUid,
        out EntityUid gridUid,
        out MapGridComponent grid)
    {
        gridUid = default;
        grid = default!;

        if (preferredGridUid is { } preferred &&
            _gridQuery.TryComp(preferred, out var preferredGrid))
        {
            gridUid = preferred;
            grid = preferredGrid!;
            return true;
        }

        if (_gridQuery.TryComp(mapUid, out var mapGrid))
        {
            gridUid = mapUid;
            grid = mapGrid!;
            return true;
        }

        if (TryComp(mapUid, out TransformComponent? mapXform))
        {
            var children = mapXform.ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                if (_gridQuery.TryComp(child, out var childGrid))
                {
                    gridUid = child;
                    grid = childGrid!;
                    return true;
                }
            }
        }

        return false;
    }

    private bool TryGetHighGroundDistance(
        Entity<CMUZPhysicsComponent?> target,
        Entity<CMUZLevelMapComponent> checkingMap,
        MapGridComponent checkingGrid,
        Vector2i checkingTile,
        Vector2 worldPos,
        int floor,
        out float distance,
        ref bool stickyGround)
    {
        distance = 0f;
        var found = false;
        var bestDistance = 0f;
        var bestSticky = false;
        var bestScore = float.MaxValue;
        var bestIsCurrentTile = false;
        var gridLocal = _map.WorldToLocal(checkingMap, checkingGrid, worldPos) / checkingGrid.TileSize;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var tile = checkingTile + new Vector2i(x, y);
                var isCurrentTile = x == 0 && y == 0;
                var query = _map.GetAnchoredEntitiesEnumerator(checkingMap, checkingGrid, tile);

                while (query.MoveNext(out var uid))
                {
                    if (!_highgroundQuery.TryComp(uid, out var heightComp))
                        continue;

                    if (floor == 0 && heightComp.SupportOnlyFromAbove)
                        continue;

                    if (heightComp.HeightCurve.Count == 0)
                        continue;

                    var local = gridLocal - new Vector2(tile.X, tile.Y);
                    if (!TryGetHighGroundCurveT(uid.Value, heightComp, local, isCurrentTile, out var t))
                        continue;

                    var candidateDistance = GetHighGroundDistance(target.Comp!, heightComp, t, floor);
                    var score = MathF.Abs(candidateDistance);

                    if (!ShouldReplaceHighGroundCandidate(isCurrentTile, score, found, bestIsCurrentTile, bestScore))
                        continue;

                    found = true;
                    bestScore = score;
                    bestIsCurrentTile = isCurrentTile;
                    bestDistance = candidateDistance;
                    bestSticky = ShouldUseStickyGround(isCurrentTile, target.Comp!.Velocity, heightComp);
                }
            }
        }

        if (!found)
            return false;

        distance = bestDistance;
        stickyGround = bestSticky;
        return true;
    }

    private bool TryGetSweptStickyMoveGroundSnapDistance(
        Entity<CMUZPhysicsComponent> target,
        MoveEvent args,
        float currentDistanceToGround,
        bool currentStickyGround,
        out float distance)
    {
        distance = 0f;

        var oldMapCoordinates = _transform.ToMapCoordinates(args.OldPosition, false);
        var newMapCoordinates = _transform.ToMapCoordinates(args.NewPosition, false);
        if (oldMapCoordinates.MapId == MapId.Nullspace ||
            newMapCoordinates.MapId == MapId.Nullspace ||
            oldMapCoordinates.MapId != newMapCoordinates.MapId)
        {
            return false;
        }

        var delta = newMapCoordinates.Position - oldMapCoordinates.Position;
        var moveDistance = delta.Length();
        if (moveDistance <= 0.001f)
            return false;

        var xform = Transform(target);
        if (xform.MapID != newMapCoordinates.MapId ||
            xform.MapUid is not { } mapUid ||
            !_zMapQuery.TryComp(mapUid, out var zMapComp) ||
            !TryGetZLevelGrid(mapUid, xform.GridUid, out var mapGrid))
        {
            return false;
        }

        var currentGroundSnapDistance = GetMoveGroundSnapDistance(currentDistanceToGround, currentStickyGround);
        var bestSnappedLocalPosition = target.Comp.LocalPosition - currentGroundSnapDistance;
        if (ShouldProcessImmediateMoveSnapZLevelTransition(_net.IsClient, bestSnappedLocalPosition, currentStickyGround))
            return false;

        var sampleCount = Math.Clamp(
            (int)MathF.Ceiling(moveDistance / MoveGroundSnapSweepStep),
            1,
            MaxMoveGroundSnapSweepSamples);

        var found = false;
        var bestDistance = 0f;
        Entity<CMUZLevelMapComponent> checkingMap = (mapUid, zMapComp);

        for (var i = 1; i < sampleCount; i++)
        {
            var t = i / (float) sampleCount;
            var sampleWorldPosition = Vector2.Lerp(oldMapCoordinates.Position, newMapCoordinates.Position, t);

            if (!TryGetSweptStickyHighGroundDistance(
                    target,
                    checkingMap,
                    mapGrid,
                    oldMapCoordinates.Position,
                    newMapCoordinates.Position,
                    sampleWorldPosition,
                    bestSnappedLocalPosition,
                    out var candidateDistance,
                    out var candidateSnappedLocalPosition))
            {
                continue;
            }

            found = true;
            bestDistance = candidateDistance;
            bestSnappedLocalPosition = candidateSnappedLocalPosition;
        }

        if (!found)
            return false;

        distance = bestDistance;
        return true;
    }

    private bool TryGetSweptStickyHighGroundDistance(
        Entity<CMUZPhysicsComponent> target,
        Entity<CMUZLevelMapComponent> checkingMap,
        MapGridComponent checkingGrid,
        Vector2 oldWorldPosition,
        Vector2 newWorldPosition,
        Vector2 sampleWorldPosition,
        float bestSnappedLocalPosition,
        out float distance,
        out float snappedLocalPosition)
    {
        distance = 0f;
        snappedLocalPosition = 0f;

        var checkingTile = _map.WorldToTile(checkingMap, checkingGrid, sampleWorldPosition);
        var oldGridLocal = _map.WorldToLocal(checkingMap, checkingGrid, oldWorldPosition) / checkingGrid.TileSize;
        var newGridLocal = _map.WorldToLocal(checkingMap, checkingGrid, newWorldPosition) / checkingGrid.TileSize;
        var sampleGridLocal = _map.WorldToLocal(checkingMap, checkingGrid, sampleWorldPosition) / checkingGrid.TileSize;

        var found = false;
        var bestDistance = 0f;
        var bestLocalPosition = 0f;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var tile = checkingTile + new Vector2i(x, y);
                var isCurrentTile = x == 0 && y == 0;
                var tileOrigin = new Vector2(tile.X, tile.Y);
                var query = _map.GetAnchoredEntitiesEnumerator(checkingMap, checkingGrid, tile);

                while (query.MoveNext(out var uid))
                {
                    if (!_highgroundQuery.TryComp(uid, out var heightComp))
                        continue;

                    if (heightComp.SupportOnlyFromAbove ||
                        heightComp.HeightCurve.Count == 0)
                    {
                        continue;
                    }

                    var sampleLocal = sampleGridLocal - tileOrigin;
                    if (!TryGetHighGroundCurveT(uid.Value, heightComp, sampleLocal, isCurrentTile, out var sampleT))
                        continue;

                    var oldT = GetHighGroundCurveT(uid.Value, heightComp, oldGridLocal - tileOrigin);
                    var newT = GetHighGroundCurveT(uid.Value, heightComp, newGridLocal - tileOrigin);
                    if (!ShouldUseSweptStickyHighGround(heightComp, oldT, newT, target.Comp.Velocity))
                        continue;

                    var candidateDistance = GetHighGroundDistance(target.Comp, heightComp, sampleT, 0);
                    var candidateSnappedLocalPosition = target.Comp.LocalPosition - candidateDistance;
                    if (!ShouldUseSweptStickyMoveSnap(candidateSnappedLocalPosition, bestSnappedLocalPosition) ||
                        (found && candidateSnappedLocalPosition <= bestLocalPosition + 0.001f))
                    {
                        continue;
                    }

                    found = true;
                    bestDistance = candidateDistance;
                    bestLocalPosition = candidateSnappedLocalPosition;
                }
            }
        }

        if (!found)
            return false;

        distance = bestDistance;
        snappedLocalPosition = bestLocalPosition;
        return true;
    }

    private bool TryGetHighGroundCurveT(
        EntityUid highGround,
        CMUZLevelHighGroundComponent heightComp,
        Vector2 local,
        bool isCurrentTile,
        out float t)
    {
        t = 0f;

        if (isCurrentTile)
        {
            if (local.X < 0f || local.X > 1f || local.Y < 0f || local.Y > 1f)
                return false;

            t = GetHighGroundCurveT(highGround, heightComp, local);
            return true;
        }

        if (IsFlatHighGround(heightComp))
        {
            if (local.X < -HighGroundEdgeSupport ||
                local.X > 1f + HighGroundEdgeSupport ||
                local.Y < -HighGroundEdgeSupport ||
                local.Y > 1f + HighGroundEdgeSupport)
            {
                return false;
            }

            t = GetHighGroundCurveT(highGround, heightComp, local);
            return true;
        }

        if (heightComp.Corner)
        {
            if (local.X < -HighGroundEdgeSupport ||
                local.X > 1f + HighGroundEdgeSupport ||
                local.Y < -HighGroundEdgeSupport ||
                local.Y > 1f + HighGroundEdgeSupport)
            {
                return false;
            }

            t = GetHighGroundCurveT(highGround, heightComp, local);
            return IsNearHighGroundTopEdge(heightComp, t);
        }

        if (!TryGetHighGroundRampAxes(highGround, local, out var ramp, out var side))
            return false;

        if (!IsNearHighGroundTopEdge(heightComp, ramp) ||
            side < -HighGroundEdgeSupport ||
            side > 1f + HighGroundEdgeSupport)
        {
            return false;
        }

        t = ramp;
        return true;
    }

    private float GetHighGroundCurveT(EntityUid highGround, CMUZLevelHighGroundComponent heightComp, Vector2 local)
    {
        if (heightComp.Corner)
        {
            var dir = _transform.GetWorldRotation(highGround).GetCardinalDir();
            return dir switch
            {
                Direction.East => (local.X + 1f - local.Y) / 2f,
                Direction.West => (1f - local.X + local.Y) / 2f,
                Direction.North => (local.X + local.Y) / 2f,
                Direction.South => (1f - local.X + 1f - local.Y) / 2f,
                _ => 0.5f,
            };
        }

        if (TryGetHighGroundRampAxes(highGround, local, out var ramp, out _))
            return ramp;

        return 0.5f;
    }

    private bool TryGetHighGroundRampAxes(EntityUid highGround, Vector2 local, out float ramp, out float side)
    {
        var dir = _transform.GetWorldRotation(highGround).GetCardinalDir();

        (ramp, side) = dir switch
        {
            Direction.East => (local.X, local.Y),
            Direction.West => (1f - local.X, local.Y),
            Direction.North => (local.Y, local.X),
            Direction.South => (1f - local.Y, local.X),
            _ => (0.5f, 0.5f),
        };

        return dir is Direction.East or Direction.West or Direction.North or Direction.South;
    }

    private static bool IsFlatHighGround(CMUZLevelHighGroundComponent heightComp)
    {
        if (heightComp.HeightCurve.Count <= 1)
            return true;

        var first = heightComp.HeightCurve[0];
        for (var i = 1; i < heightComp.HeightCurve.Count; i++)
        {
            if (MathF.Abs(heightComp.HeightCurve[i] - first) > 0.01f)
                return false;
        }

        return true;
    }

    private static bool IsNearHighGroundTopEdge(CMUZLevelHighGroundComponent heightComp, float t)
    {
        if (heightComp.HeightCurve.Count <= 1)
            return t >= -HighGroundEdgeSupport && t <= 1f + HighGroundEdgeSupport;

        var first = heightComp.HeightCurve[0];
        var last = heightComp.HeightCurve[^1];

        if (first > last + 0.01f)
            return t >= -HighGroundEdgeSupport && t <= 0f;

        return t >= 1f && t <= 1f + HighGroundEdgeSupport;
    }

    private float GetHighGroundDistance(
        CMUZPhysicsComponent zPhysics,
        CMUZLevelHighGroundComponent heightComp,
        float t,
        int floor)
    {
        t = Math.Clamp(t, 0f, 1f);

        var curve = heightComp.HeightCurve;
        if (curve.Count == 1)
            return zPhysics.LocalPosition + floor - curve[0];

        var step = 1f / (curve.Count - 1);
        var index = (int)(t / step);
        var frac = (t - index * step) / step;

        var y0 = curve[Math.Clamp(index, 0, curve.Count - 1)];
        var y1 = curve[Math.Clamp(index + 1, 0, curve.Count - 1)];

        return zPhysics.LocalPosition + floor - MathHelper.Lerp(y0, y1, frac);
    }

    /// <summary>
    /// Checks whether there is a ceiling above the specified entity (tiles on the layer above).
    /// If there are no Z-levels above, false will be returned.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(EntityUid ent, Entity<CMUZLevelMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return false;

        if (!TryMapUp(currentMapUid.Value, out var mapAboveUid))
            return false;

        if (!TryGetZLevelGrid(mapAboveUid.Value, null, out var mapAboveGrid))
            return false;

        if (_map.TryGetTileRef(mapAboveUid.Value, mapAboveGrid, _transform.GetWorldPosition(ent), out var tileRef) &&
            !tileRef.Tile.IsEmpty)
            return true;

        return false;
    }

    /// <summary>
    /// Checks whether there is a ceiling above the specified entity (tiles on the layer above).
    /// If there are no Z-levels above, false will be returned.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(Vector2i indices, Entity<CMUZLevelMapComponent?> map)
    {
        if (!Resolve(map, ref map.Comp, false))
            return false;

        if (!TryMapUp(map, out var mapAboveUid))
            return false;

        if (!TryGetZLevelGrid(mapAboveUid.Value, null, out var mapAboveGrid))
            return false;

        if (_map.TryGetTileRef(mapAboveUid.Value, mapAboveGrid, indices, out var tileRef) &&
            !tileRef.Tile.IsEmpty)
            return true;

        return false;
    }

    /// <summary>
    /// Sets the vertical velocity for the entity. Positive values make the entity fly upward. Negative values make it fly downward.
    /// </summary>
    [PublicAPI]
    public void SetZVelocity(Entity<CMUZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.Velocity = newVelocity;
        DirtyField(ent, ent.Comp, nameof(CMUZPhysicsComponent.Velocity));
        WakeZPhysics(ent);
    }

    /// <summary>
    /// Sets the local vertical position for an entity inside its current Z-level.
    /// </summary>
    [PublicAPI]
    public void SetZLocalPosition(Entity<CMUZPhysicsComponent?> ent, float localPosition)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        if (Math.Abs(ent.Comp.LocalPosition - localPosition) <= 0.01f)
            return;

        ent.Comp.LocalPosition = localPosition;
        DirtyField(ent, ent.Comp, nameof(CMUZPhysicsComponent.LocalPosition));
        WakeZPhysics(ent);
    }

    /// <summary>
    /// Add the vertical velocity for the entity. Positive values make the entity fly upward. Negative values make it fly downward.
    /// </summary>
    [PublicAPI]
    public void AddZVelocity(Entity<CMUZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.Velocity += newVelocity;
        DirtyField(ent, ent.Comp, nameof(CMUZPhysicsComponent.Velocity));
        WakeZPhysics(ent);
    }

    [PublicAPI]
    public bool TryMove(EntityUid ent, int offset, Entity<CMUZLevelMapComponent?>? map = null)
    {
        map ??= Transform(ent).MapUid;

        if (map is null)
            return false;

        if (!TryMapOffset(map.Value, offset, out _, out var targetMapComp))
            return false;

        SetMapCoordinatesWithoutMoveSnap(ent, new MapCoordinates(_transform.GetWorldPosition(ent), targetMapComp.MapId));

        var ev = new CMUZLevelMoveEvent(offset);
        RaiseLocalEvent(ent, ev);

        return true;
    }

    private void SetMapCoordinatesWithoutMoveSnap(EntityUid uid, MapCoordinates target)
    {
        var added = _moveSnapSuppressed.Add(uid);
        try
        {
            _transform.SetMapCoordinates(uid, target);
        }
        finally
        {
            if (added)
                _moveSnapSuppressed.Remove(uid);
        }
    }

    [PublicAPI]
    public bool TryMoveUp(EntityUid ent)
    {
        return TryMove(ent, 1);
    }

    [PublicAPI]
    public bool TryMoveDown(EntityUid ent)
    {
        return TryMove(ent, -1);
    }

    [PublicAPI]
    public bool TryMoveDownOrChasm(EntityUid ent)
    {
        if (TryMoveDown(ent))
            return true;

        //welp, that default Chasm behavior. Not really good, but ok for now.
        if (HasComp<ChasmFallingComponent>(ent))
            return false; //Already falling

        var audio = new SoundPathSpecifier("/Audio/Effects/falling.ogg");
        _audio.PlayPredicted(audio, Transform(ent).Coordinates, ent);
        var falling = AddComp<ChasmFallingComponent>(ent);
        falling.NextDeletionTime = _timing.CurTime + falling.DeletionTime;
        _blocker.UpdateCanMove(ent);

        return false;
    }
}

/// <summary>
/// Is called on an entity when it moves between z-levels.
/// </summary>
/// <param name="offset">How many levels were crossed. If negative, it means there was a downward movement. If positive, it means an upward movement.</param>
public sealed class CMUZLevelMoveEvent(int offset) : EntityEventArgs
{
    public int Offset = offset;
}

/// <summary>
/// Is triggered when an entity falls to the lower z-levels under the force of gravity
/// </summary>
public sealed class CMUZLevelFallEvent : EntityEventArgs;

/// <summary>
/// It is called on an entity when it hits the floor or ceiling with force.
/// </summary>
/// <param name="impactPower">The speed at the moment of impact. Always positive</param>
public sealed class CMUZLevelHitEvent(float impactPower) : EntityEventArgs
{
    public float ImpactPower = impactPower;
}
