using System.Numerics;
using Content.Server._CMU14.ZLevels.Core;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared._CMU14.ZLevels.Core.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._CMU14.ZLevels.Weather;

/// <summary>
/// Keeps a <see cref="MarkerWeatherblocker"/> marker on the level below every non-empty tile of a z-level map.
/// This makes weather respect the floor of the level above, even when the lower tile itself has no roof.
/// </summary>
public sealed partial class CMUZLevelWeatherBlockerSystem : EntitySystem
{
    private static readonly EntProtoId WeatherBlockerProto = "MarkerWeatherblocker";

    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<CMUZLevelWeatherBlockerComponent> _markerQuery;

    public override void Initialize()
    {
        base.Initialize();

        _markerQuery = GetEntityQuery<CMUZLevelWeatherBlockerComponent>();

        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<CMUZLevelMapComponent, EntityTerminatingEvent>(OnMapTerminating);
    }

    /// <summary>
    /// Rebuilds the generated weather blockers for a z-network. Called by the network-updated handler in
    /// <see cref="Roof.CMURoofSystem"/> because the event bus only allows a single subscription per
    /// component/event pair.
    /// </summary>
    public void RebuildNetwork(Entity<CMUZLevelsNetworkComponent> network)
    {
        ClearMarkers(network);

        if (!_zLevels.TryGetDepthBounds(network, out var minDepth, out var maxDepth))
            return;

        for (var depth = minDepth; depth <= maxDepth; depth++)
        {
            if (!_zLevels.TryGetMapAtDepth(network, depth, out var map))
                continue;

            if (!TryComp<CMUZLevelMapComponent>(map, out var zMap) || zMap.MapBelow is not { } mapBelow)
                continue;

            if (!_zLevels.TryGetZLevelGrid(map, null, out var upperGridUid, out var upperGrid))
                continue;

            if (!_zLevels.TryGetZLevelGrid(mapBelow, null, out var lowerGridUid, out var lowerGrid))
                continue;

            var enumerator = _map.GetAllTilesEnumerator(upperGridUid, upperGrid);
            while (enumerator.MoveNext(out var tileRef))
            {
                if (tileRef is not { } tile || tile.Tile.IsEmpty)
                    continue;

                EnsureMarker(lowerGridUid, lowerGrid, map, network.Owner, tile.GridIndices);
            }
        }
    }

    private void OnTileChanged(ref TileChangedEvent args)
    {
        if (!TryGetMapUid(args.Entity, out var mapUid) ||
            !TryComp<CMUZLevelMapComponent>(mapUid, out var zMap) ||
            zMap.MapBelow is not { } mapBelow)
        {
            return;
        }

        if (!_zLevels.TryGetZLevelGrid(mapBelow, null, out var lowerGridUid, out var lowerGrid))
            return;

        foreach (var change in args.Changes)
        {
            var indices = change.GridIndices;

            if (change.NewTile.IsEmpty)
            {
                RemoveMarker(lowerGridUid, lowerGrid, mapUid, indices);
                continue;
            }

            EnsureMarker(lowerGridUid, lowerGrid, mapUid, zMap.NetworkUid, indices);
        }
    }

    private void OnMapTerminating(Entity<CMUZLevelMapComponent> ent, ref EntityTerminatingEvent args)
    {
        var toDelete = new List<EntityUid>();

        var query = EntityQueryEnumerator<CMUZLevelWeatherBlockerComponent>();
        while (query.MoveNext(out var uid, out var marker))
        {
            if (marker.SourceMap == ent.Owner)
                toDelete.Add(uid);
        }

        foreach (var uid in toDelete)
        {
            if (!TerminatingOrDeleted(uid))
                Del(uid);
        }
    }

    private void ClearMarkers(Entity<CMUZLevelsNetworkComponent> network)
    {
        var toDelete = new List<EntityUid>();

        var query = EntityQueryEnumerator<CMUZLevelWeatherBlockerComponent>();
        while (query.MoveNext(out var uid, out var marker))
        {
            if (marker.NetworkUid == network.Owner || !EntityManager.EntityExists(marker.NetworkUid))
                toDelete.Add(uid);
        }

        foreach (var uid in toDelete)
        {
            if (!TerminatingOrDeleted(uid))
                Del(uid);
        }
    }

    private void EnsureMarker(
        EntityUid lowerGridUid,
        MapGridComponent lowerGrid,
        EntityUid sourceMap,
        EntityUid networkUid,
        Vector2i indices)
    {
        // Already covered by a marker generated for this source map?
        var anchored = _map.GetAnchoredEntitiesEnumerator(lowerGridUid, lowerGrid, indices);
        while (anchored.MoveNext(out var ent))
        {
            if (ent is not { } markerUid || !_markerQuery.TryComp(markerUid, out var existing))
                continue;

            if (existing.SourceMap != sourceMap || existing.Tile != indices)
                continue;

            if (existing.NetworkUid != networkUid)
            {
                existing.NetworkUid = networkUid;
            }

            return;
        }

        var marker = Spawn(WeatherBlockerProto, _map.GridTileToLocal(lowerGridUid, lowerGrid, indices));
        var markerComp = EnsureComp<CMUZLevelWeatherBlockerComponent>(marker);
        markerComp.NetworkUid = networkUid;
        markerComp.SourceMap = sourceMap;
        markerComp.Tile = indices;

        if (TryComp<TransformComponent>(marker, out var xform) && !xform.Anchored)
            _transform.AnchorEntity(marker, xform, lowerGridUid, lowerGrid, indices);
    }

    private void RemoveMarker(
        EntityUid lowerGridUid,
        MapGridComponent lowerGrid,
        EntityUid sourceMap,
        Vector2i indices)
    {
        var toDelete = new List<EntityUid>();

        var anchored = _map.GetAnchoredEntitiesEnumerator(lowerGridUid, lowerGrid, indices);
        while (anchored.MoveNext(out var ent))
        {
            if (ent is not { } markerUid || !_markerQuery.TryComp(markerUid, out var marker))
                continue;

            if (marker.SourceMap != sourceMap || marker.Tile != indices)
                continue;

            toDelete.Add(markerUid);
        }

        foreach (var uid in toDelete)
        {
            if (!TerminatingOrDeleted(uid))
                Del(uid);
        }
    }

    private bool TryGetMapUid(EntityUid gridUid, out EntityUid mapUid)
    {
        // Some maps (including maps loaded from YAML) are both a map and a grid.
        if (HasComp<CMUZLevelMapComponent>(gridUid))
        {
            mapUid = gridUid;
            return true;
        }

        if (TryComp<TransformComponent>(gridUid, out var xform) && xform.MapUid is { } resolved)
        {
            mapUid = resolved;
            return true;
        }

        mapUid = default;
        return false;
    }
}
