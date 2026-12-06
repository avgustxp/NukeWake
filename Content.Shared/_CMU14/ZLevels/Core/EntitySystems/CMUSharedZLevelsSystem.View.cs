using System.Numerics;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Actions;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    [Dependency] protected ITileDefinitionManager TilDefMan = default!;

    private readonly CMUZLevelOpeningCache _sharedOpeningCache = new();
    private readonly List<Entity<MapGridComponent>> _openingGridScratch = new();

    private void InitView()
    {
        SubscribeLocalEvent<CMUZLevelViewerComponent, MoveEvent>(OnViewerMove);
        SubscribeLocalEvent<CMUZLevelViewerComponent, CMUToggleZLevelLookUpAction>(OnToggleLookUp);
    }

    protected void InvalidateSharedOpeningCache(EntityUid gridUid)
    {
        _sharedOpeningCache.RemoveGrid(gridUid);
    }

    protected void InvalidateSharedOpeningCache(ref TileChangedEvent args)
    {
        _sharedOpeningCache.InvalidateTiles(args.Entity, args.Changes);
    }

    protected virtual void OnViewerMove(Entity<CMUZLevelViewerComponent> ent, ref MoveEvent args)
    {
        if (!ent.Comp.LookUp)
            return;

        if (!HasOpaqueAbove(ent))
            return;

        TryDisableLookUp(ent);
    }

    private void OnToggleLookUp(Entity<CMUZLevelViewerComponent> ent, ref CMUToggleZLevelLookUpAction args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (HasOpaqueAbove(ent))
        {
            _popup.PopupClient(Loc.GetString("cmu-zlevel-look-up-fail"), ent, ent, PopupType.SmallCaution);
            return;
        }

        ent.Comp.LookUp = !ent.Comp.LookUp;
        DirtyField(ent, ent.Comp, nameof(CMUZLevelViewerComponent.LookUp));

        if (ent.Comp.LookUp)
        {
            var ev = new CMUZLevelLookUpEnabledEvent();
            RaiseLocalEvent(ent, ev);
        }

        _popup.PopupClient(Loc.GetString(ent.Comp.LookUp
            ? "cmu-zlevel-look-up-enabled"
            : "cmu-zlevel-look-up-disabled"), ent, ent, PopupType.SmallCaution);
    }

    public bool TryDisableLookUp(EntityUid uid)
    {
        if (!TryComp<CMUZLevelViewerComponent>(uid, out var viewer) ||
            !viewer.LookUp)
        {
            return false;
        }

        viewer.LookUp = false;
        DirtyField(uid, viewer, nameof(CMUZLevelViewerComponent.LookUp));
        return true;
    }

    public bool HasOpaqueAbove(EntityUid ent, Entity<CMUZLevelMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return false;

        if (!TryMapUp(currentMapUid.Value, out var mapAboveUid))
            return false;

        if (!TryGetZLevelGrid(mapAboveUid.Value, null, out var mapAboveGridUid, out var mapAboveGrid))
            return false;

        return !CMUZLevelOpeningCache.IsOpeningTile(mapAboveGridUid, mapAboveGrid, _transform.GetWorldPosition(ent), _map, TilDefMan);
    }

    public bool HasZLevelEye(CMUZLevelViewerComponent viewer, EntityUid targetMap)
    {
        foreach (var eye in viewer.Eyes)
        {
            if (_xformQuery.TryComp(eye, out var eyeXform) &&
                eyeXform.MapUid == targetMap)
            {
                return true;
            }
        }

        return false;
    }

    public bool TryFindOpeningNear(EntityUid map, Vector2 position, float radius, out Vector2 openingPosition)
    {
        openingPosition = default;

        if (!TryGetZLevelGrid(map, null, out _, out _))
        {
            openingPosition = position;
            return true;
        }

        if (!_mapQuery.TryComp(map, out var mapComp))
            return false;

        return _sharedOpeningCache.TryFindNearestOpeningCenterNear(
            mapComp.MapId,
            position,
            radius,
            out openingPosition,
            _openingGridScratch,
            _mapManager,
            _map,
            _transform,
            TilDefMan,
            edgeOnly: false);
    }

    public bool TryFindZShotOpening(
        EntityUid sourceMap,
        EntityUid targetMap,
        int offset,
        Vector2 from,
        Vector2 to,
        out Vector2 opening,
        bool preferOpeningAwayFromSource = false,
        float maxSourceDistanceFromOpeningEdgeTiles = float.PositiveInfinity)
    {
        opening = default;
        if (offset == 0)
            return false;

        var openingMap = offset < 0 ? sourceMap : targetMap;
        if (!TryGetZLevelGrid(openingMap, null, out var gridUid, out var grid))
            return false;

        var sourceTile = preferOpeningAwayFromSource
            ? _map.WorldToTile(gridUid, grid, from)
            : default;
        var fallbackOpening = Vector2.Zero;
        var hasFallbackOpening = false;
        var maxSourceDistanceFromOpeningCenter = float.IsPositiveInfinity(maxSourceDistanceFromOpeningEdgeTiles)
            ? float.PositiveInfinity
            : grid.TileSize * (0.5f + Math.Max(0f, maxSourceDistanceFromOpeningEdgeTiles));
        var maxSourceDistanceSquared = maxSourceDistanceFromOpeningCenter * maxSourceDistanceFromOpeningCenter;
        var selectedOpening = Vector2.Zero;

        bool TryUseOpeningTile(Vector2i tile)
        {
            if (_map.TryGetTileRef(gridUid, grid, tile, out var tileRef) &&
                !CMUZLevelOpeningCache.IsOpeningTile(tileRef.Tile, TilDefMan))
            {
                return false;
            }

            var openingCenter = _transform.ToMapCoordinates(_map.ToCenterCoordinates(gridUid, tile, grid)).Position;
            if (Vector2.DistanceSquared(from, openingCenter) > maxSourceDistanceSquared)
                return false;

            if (preferOpeningAwayFromSource &&
                tile == sourceTile)
            {
                if (!hasFallbackOpening)
                {
                    fallbackOpening = openingCenter;
                    hasFallbackOpening = true;
                }

                return false;
            }

            selectedOpening = openingCenter;
            return true;
        }

        var localFrom = _map.WorldToLocal(gridUid, grid, from) / grid.TileSize;
        var localTo = _map.WorldToLocal(gridUid, grid, to) / grid.TileSize;
        var localDelta = localTo - localFrom;
        var currentTile = new Vector2i((int) MathF.Floor(localFrom.X), (int) MathF.Floor(localFrom.Y));
        var endTile = new Vector2i((int) MathF.Floor(localTo.X), (int) MathF.Floor(localTo.Y));

        var stepX = Math.Sign(localDelta.X);
        var stepY = Math.Sign(localDelta.Y);
        var tDeltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1f / localDelta.X);
        var tDeltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1f / localDelta.Y);
        var nextBoundaryX = stepX > 0 ? currentTile.X + 1f : currentTile.X;
        var nextBoundaryY = stepY > 0 ? currentTile.Y + 1f : currentTile.Y;
        var tMaxX = stepX == 0 ? float.PositiveInfinity : (nextBoundaryX - localFrom.X) / localDelta.X;
        var tMaxY = stepY == 0 ? float.PositiveInfinity : (nextBoundaryY - localFrom.Y) / localDelta.Y;

        while (true)
        {
            if (TryUseOpeningTile(currentTile))
            {
                opening = selectedOpening;
                return true;
            }

            if (currentTile == endTile)
                break;

            if (tMaxX < tMaxY)
            {
                currentTile += new Vector2i(stepX, 0);
                tMaxX += tDeltaX;
            }
            else if (tMaxY < tMaxX)
            {
                currentTile += new Vector2i(0, stepY);
                tMaxY += tDeltaY;
            }
            else
            {
                currentTile += new Vector2i(stepX, stepY);
                tMaxX += tDeltaX;
                tMaxY += tDeltaY;
            }
        }

        if (hasFallbackOpening)
        {
            opening = fallbackOpening;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the straight line between two points on <paramref name="map"/> only crosses
    /// opening tiles. Used by cross-Z aiming to tell a hole in the floor from solid ground.
    /// </summary>
    public bool IsZShotPathOpen(EntityUid map, Vector2 from, Vector2 to)
    {
        if (!TryGetZLevelGrid(map, null, out var gridUid, out var grid))
            return false;

        var distance = Vector2.Distance(from, to);
        var step = MathF.Max(0.1f, grid.TileSize * 0.5f);
        var steps = Math.Max(1, (int) MathF.Ceiling(distance / step));

        for (var i = 0; i <= steps; i++)
        {
            var position = Vector2.Lerp(from, to, i / (float) steps);
            if (!CMUZLevelOpeningCache.IsOpeningTile(gridUid, grid, position, _map, TilDefMan))
                return false;
        }

        return true;
    }
}

public sealed partial class CMUToggleZLevelLookUpAction : InstantActionEvent
{
}

public record struct CMUZLevelLookUpEnabledEvent;
