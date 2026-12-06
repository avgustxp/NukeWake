using Content.Shared._CMU14.ZLevels.Core;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared._CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._CMU14.ZLevels.Roof;

/// <summary>
/// Systems that automatically covers tiles with roofs (or removes roofs)
/// if there is a tile on one of the levels above in the ZLevels network.
/// </summary>
public abstract partial class CMUSharedRoofSystem : EntitySystem
{
    [Dependency] protected CMUSharedZLevelsSystem ZLevel = default!;
    [Dependency] protected SharedRoofSystem Roof = default!;
    [Dependency] protected SharedMapSystem Map = default!;
    [Dependency] protected ITileDefinitionManager TilDefMan = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUZLevelMapComponent, TileChangedEvent>(OnTileChanged);
    }

    /// <summary>
    /// When changing tiles, we iteratively go down to the end of the ZLevels network, repeatedly calculating whether the tiles at the bottom now have a roof or not.
    /// </summary>
    private void OnTileChanged(Entity<CMUZLevelMapComponent> ent, ref TileChangedEvent args)
    {
        if (!ZLevel.TryGetZLevelGrid(ent, null, out var currentGridUid, out var currentMapGrid))
            return;

        // A newly created mapping level starts without a roof component on its child grid. Create it here so
        // changes on that level can still update the roofs of the levels below.
        var currentRoof = EnsureComp<RoofComponent>(currentGridUid);

        if (args.Changes.Length == 0)
            return;

        Dictionary<Vector2i, bool> roofMap = new();
        foreach (var change in args.Changes)
        {
            var roovedAbove = Roof.IsRooved((currentGridUid, currentMapGrid, currentRoof), change.GridIndices);
            var roovedTile = !CMUZLevelOpeningCache.IsOpeningTile(change.NewTile, TilDefMan);
            roofMap.Add(change.GridIndices, roovedAbove || roovedTile);
        }

        var mapsBelow = ZLevel.GetAllMapsBelow(ent);

        if (mapsBelow.Count == 0)
            return;

        foreach (var mapBelow in mapsBelow)
        {
            if (!ZLevel.TryGetZLevelGrid(mapBelow, null, out var gridBelowUid, out var mapGridBelow))
                continue;

            var roofBelow = EnsureComp<RoofComponent>(gridBelowUid);
            var coveredByThisLevel = new List<Vector2i>();

            foreach (var (indices, rooved) in roofMap)
            {
                Roof.SetRoof((gridBelowUid, mapGridBelow, roofBelow), indices, rooved);

                if (Map.TryGetTile(mapGridBelow, indices, out var tile) && !tile.IsEmpty)
                    coveredByThisLevel.Add(indices);
            }

            foreach (var indices in coveredByThisLevel)
            {
                roofMap[indices] = true;
            }
        }
    }
}
