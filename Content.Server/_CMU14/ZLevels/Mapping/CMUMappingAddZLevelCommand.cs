using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Administration;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._CMU14.ZLevels.Mapping;

/// <summary>
///     Creates an empty upper z-level above the map the player is currently on and registers it in that
///     map's z-network. Used by the mapping screen.
/// </summary>
[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUMappingAddZLevelCommand : LocalizedEntityCommands
{
    [Dependency] private CMUZLevelsSystem _zLevel = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private AtmosphereSystem _atmosphere = default!;

    public override string Command => "znetwork-add-above";
    public override string Description => "Creates an empty z-level above the current map and adds it to the map's z-network.";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (player.AttachedEntity is not { Valid: true } playerEnt)
        {
            shell.WriteError("You have no attached entity.");
            return;
        }

        if (!EntityManager.TryGetComponent<TransformComponent>(playerEnt, out var xform) ||
            xform.MapUid is not { } mapUid)
        {
            shell.WriteError("Could not resolve your current map.");
            return;
        }

        if (!_zLevel.TryGetZNetwork(mapUid, out var network))
        {
            shell.WriteError($"Map {EntityManager.ToPrettyString(mapUid)} is not part of a z-level network.");
            return;
        }

        if (!EntityManager.TryGetComponent<CMUZLevelMapComponent>(mapUid, out var levelMap))
        {
            shell.WriteError($"Map {EntityManager.ToPrettyString(mapUid)} has no z-level data.");
            return;
        }

        var depth = levelMap.Depth + 1;
        if (network.Value.Comp.ZLevels.ContainsKey(depth))
        {
            shell.WriteError($"A z-level already exists at depth {depth}.");
            return;
        }

        // In this fork z-level maps are map entities that also own their grid.
        if (!EntityManager.TryGetComponent<MapGridComponent>(mapUid, out var sourceGrid))
        {
            shell.WriteError($"Map {EntityManager.ToPrettyString(mapUid)} is not a grid map, cannot copy its layout.");
            return;
        }

        // Keep it paused, like every other map loaded through the mapping z-network command.
        var newMap = _map.CreateMap(out var newMapId, runMapInit: false);
        _meta.SetEntityName(newMap, $"{MetaDataName(mapUid)} [{depth}]");

        var newGrid = EntityManager.EnsureComponent<MapGridComponent>(newMap);

        // Copy the lower level's terrain footprint, but none of its entities. This keeps the new level empty
        // while still giving mappers the same floor layout and a base for inherited atmosphere.
        var tiles = new List<(Vector2i GridIndices, Tile Tile)>();
        var enumerator = _map.GetAllTilesEnumerator(mapUid, sourceGrid);
        while (enumerator.MoveNext(out var tileRef))
        {
            tiles.Add((tileRef.Value.GridIndices, tileRef.Value.Tile));
        }

        _map.SetTiles(newMap, newGrid, tiles);

        if (!_zLevel.TryAddMapsIntoZNetwork(network.Value, new Dictionary<EntityUid, int> { { newMap, depth } }))
        {
            _map.DeleteMap(newMapId);
            shell.WriteError($"Failed to add the new map to the z-network at depth {depth}.");
            return;
        }

        _atmosphere.InheritAtmosphere(mapUid, newMap);

        shell.WriteLine($"Created z-level {depth} ({newMap}) above {EntityManager.ToPrettyString(mapUid)}.");
    }

    private string MetaDataName(EntityUid uid)
    {
        return EntityManager.TryGetComponent<MetaDataComponent>(uid, out var meta)
            ? meta.EntityName
            : uid.ToString();
    }
}
