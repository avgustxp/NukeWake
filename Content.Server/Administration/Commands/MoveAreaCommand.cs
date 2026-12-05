using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Decals;
using Content.Server.Power.Components;
using Content.Shared.Administration;
using Content.Shared.Decals;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server.Administration.Commands;

[AdminCommand(AdminFlags.Mapping)]
public sealed class MoveAreaCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _ent = default!;
    [Dependency] private readonly ITileDefinitionManager _tileDefs = default!;

    public string Command => "movearea";
    public string Description => "Moves all tiles, decals and grid-parented entities from one rectangular tile area to another. Source tiles are replaced with desert.";
    public string Help => "movearea <gridId> <srcTileX1> <srcTileY1> <srcTileX2> <srcTileY2> <dstTileX> <dstTileY> [replacementTileId]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 7)
        {
            shell.WriteError($"Usage: {Help}");
            return;
        }

        if (!NetEntity.TryParse(args[0], out var gridNet) || !_ent.TryGetEntity(gridNet, out var gridUid) || gridUid == null)
        {
            shell.WriteError($"Invalid grid entity: {args[0]}");
            return;
        }

        if (!_ent.TryGetComponent<MapGridComponent>(gridUid.Value, out var grid))
        {
            shell.WriteError($"Entity {gridUid} is not a grid.");
            return;
        }

        if (!int.TryParse(args[1], out var x1) || !int.TryParse(args[2], out var y1) ||
            !int.TryParse(args[3], out var x2) || !int.TryParse(args[4], out var y2) ||
            !int.TryParse(args[5], out var dstX) || !int.TryParse(args[6], out var dstY))
        {
            shell.WriteError("Coordinates must be integers (tile indices).");
            return;
        }

        var replacementTileId = args.Length >= 8 ? args[7] : "ForgeFloorWastelandDesert";
        if (!_tileDefs.TryGetDefinition(replacementTileId, out var replacementDef))
        {
            shell.WriteError($"Unknown tile definition: {replacementTileId}");
            return;
        }

        var minX = Math.Min(x1, x2);
        var maxX = Math.Max(x1, x2);
        var minY = Math.Min(y1, y2);
        var maxY = Math.Max(y1, y2);

        var offset = new Vector2i(dstX - minX, dstY - minY);
        var dstMin = new Vector2i(minX + offset.X, minY + offset.Y);
        var dstMax = new Vector2i(maxX + offset.X, maxY + offset.Y);

        if (offset == Vector2i.Zero)
        {
            shell.WriteError("Destination is the same as source.");
            return;
        }

        var mapSystem = _ent.System<SharedMapSystem>();
        var decalSystem = _ent.System<DecalSystem>();
        var transformSystem = _ent.System<TransformSystem>();

        var sourceTiles = new List<(Vector2i Indices, Tile Tile)>();
        var entities = new HashSet<EntityUid>();
        var decals = new List<(uint Id, Decal Decal)>();

        // Collect tiles.
        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                var indices = new Vector2i(x, y);
                var tileRef = mapSystem.GetTileRef(gridUid.Value, grid, indices);
                sourceTiles.Add((indices, tileRef.Tile));
            }
        }

        // Collect decals from decal grid component directly (more reliable than range queries).
        if (_ent.TryGetComponent<DecalGridComponent>(gridUid.Value, out var decalGrid))
        {
            foreach (var (_, chunk) in decalGrid.ChunkCollection.ChunkCollection)
            {
                foreach (var (uid, decal) in chunk.Decals)
                {
                    // Decal coordinates are grid-local.
                    if (decal.Coordinates.X < minX || decal.Coordinates.X >= maxX + 1 ||
                        decal.Coordinates.Y < minY || decal.Coordinates.Y >= maxY + 1)
                    {
                        continue;
                    }

                    decals.Add((uid, decal));
                }
            }
        }

        // Collect entities by scanning direct grid children by local position.
        // This catches anchored entities, markers, wires/lights, items, mobs, etc.
        if (_ent.TryGetComponent<TransformComponent>(gridUid.Value, out var gridXform))
        {
            var childEnumerator = gridXform.ChildEnumerator;
            while (childEnumerator.MoveNext(out var child))
            {
                if (!_ent.TryGetComponent(child, out TransformComponent? childXform))
                    continue;
                if (childXform.ParentUid != gridUid.Value)
                    continue;
                if (_ent.HasComponent<MapGridComponent>(child) || _ent.HasComponent<MapComponent>(child))
                    continue;

                var pos = childXform.LocalPosition;
                // Include entities whose origin is inside the selected tile rectangle.
                if (pos.X < minX || pos.X >= maxX + 1 || pos.Y < minY || pos.Y >= maxY + 1)
                    continue;

                entities.Add(child);
            }
        }

        var replacementTile = new Tile(replacementDef.TileId);
        var dstTiles = new List<(Vector2i GridIndices, Tile Tile)>(sourceTiles.Count);
        var srcTiles = new List<(Vector2i GridIndices, Tile Tile)>(sourceTiles.Count);
        var dstIndexSet = new HashSet<Vector2i>(sourceTiles.Count);

        foreach (var (indices, tile) in sourceTiles)
        {
            var dstIndex = new Vector2i(indices.X + offset.X, indices.Y + offset.Y);
            dstTiles.Add((dstIndex, tile));
            dstIndexSet.Add(dstIndex);
        }

        foreach (var (indices, _) in sourceTiles)
        {
            // If this source tile is also a destination tile, destination tile data must win.
            if (dstIndexSet.Contains(indices))
                continue;

            srcTiles.Add((indices, replacementTile));
        }

        // Phase 1: unanchor and move entities (overlap-safe: no re-anchor yet).
        var movedEntityData = new List<(EntityUid Ent, bool Anchored, bool HadCable)>();
        foreach (var ent in entities)
        {
            try
            {
                if (!_ent.TryGetComponent(ent, out TransformComponent? xform))
                    continue;
                if (xform.ParentUid != gridUid.Value)
                    continue;

                var hadCable = _ent.HasComponent<CableComponent>(ent);
                if (hadCable)
                    _ent.RemoveComponent<CableComponent>(ent);

                var anchored = xform.Anchored;
                if (anchored)
                    transformSystem.Unanchor(ent, xform);

                if (_ent.Deleted(ent) || !_ent.TryGetComponent(ent, out TransformComponent? xformAfter))
                    continue;

                var newPos2 = xformAfter.LocalPosition + new Vector2(offset.X, offset.Y);
                transformSystem.SetCoordinates(ent, xformAfter, new EntityCoordinates(gridUid.Value, newPos2));

                movedEntityData.Add((ent, anchored, hadCable));
            }
            catch (Exception e)
            {
                shell.WriteError($"Failed to move entity {_ent.ToPrettyString(ent)}: {e.Message}");
            }
        }

        // Phase 2: move decals (remove old, place new).
        var movedDecals = 0;
        foreach (var (id, decal) in decals)
        {
            try
            {
                decalSystem.RemoveDecal(gridUid.Value, id);
                var newDecal = decal.WithCoordinates(decal.Coordinates + new Vector2(offset.X, offset.Y));
                if (decalSystem.TryAddDecal(newDecal, new EntityCoordinates(gridUid.Value, newDecal.Coordinates), out _))
                    movedDecals++;
            }
            catch (Exception e)
            {
                shell.WriteError($"Failed to move decal {id}: {e.Message}");
            }
        }

        // Phase 3: apply tiles. For overlap, write destination then source replacement.
        mapSystem.SetTiles(gridUid.Value, grid, dstTiles);
        mapSystem.SetTiles(gridUid.Value, grid, srcTiles);

        // Phase 4: re-anchor entities after tiles are in place.
        var movedEntities = 0;
        foreach (var (ent, anchored, hadCable) in movedEntityData)
        {
            try
            {
                if (_ent.Deleted(ent) || !_ent.TryGetComponent(ent, out TransformComponent? xformAfter))
                    continue;

                if (anchored)
                {
                    var targetTile = mapSystem.TileIndicesFor(gridUid.Value, grid, xformAfter.Coordinates);
                    transformSystem.AnchorEntity((ent, xformAfter), (gridUid.Value, grid), targetTile);
                }

                if (hadCable && !_ent.Deleted(ent))
                    _ent.EnsureComponent<CableComponent>(ent);

                movedEntities++;
            }
            catch (Exception e)
            {
                shell.WriteError($"Failed to finalize entity {_ent.ToPrettyString(ent)}: {e.Message}");
            }
        }

        shell.WriteLine($"Moved area ({minX},{minY})-({maxX},{maxY}) by ({offset.X},{offset.Y}) to ({dstMin.X},{dstMin.Y})-({dstMax.X},{dstMax.Y}) on {gridUid}. Tiles: {sourceTiles.Count}, decals: {movedDecals}, entities: {movedEntities}. Replacement: {replacementTileId}");
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(CompletionHelper.Components<MapGridComponent>(args[0], _ent), "grid"),
            2 => CompletionResult.FromHint("srcTileX1"),
            3 => CompletionResult.FromHint("srcTileY1"),
            4 => CompletionResult.FromHint("srcTileX2"),
            5 => CompletionResult.FromHint("srcTileY2"),
            6 => CompletionResult.FromHint("dstTileX (top-left)"),
            7 => CompletionResult.FromHint("dstTileY (top-left)"),
            8 => CompletionResult.FromHintOptions(CompletionHelper.PrototypeIDs<ContentTileDefinition>(), "replacement tile (default ForgeFloorWastelandDesert)"),
            _ => CompletionResult.Empty,
        };
    }
}
