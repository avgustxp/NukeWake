using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Administration;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Administration;
using Content.Shared.Light.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._CMU14.ZLevels.Mapping;

/// <summary>
///     Creates an empty upper z-level above the map the player is currently on and registers it in that
///     map's z-network. Used by the mapping screen.
/// </summary>
/// <remarks>
///     If the current map is not part of a z-network yet, one is created and the current map is registered as
///     depth 0. This means the command works on any map, even ones that have no z-level definitions (or no map
///     prototype) at all.
/// </remarks>
[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUMappingAddZLevelCommand : LocalizedEntityCommands
{
    [Dependency] private CMUZLevelsSystem _zLevel = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IMapManager _mapManager = default!;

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

        var mapName = MetaDataName(mapUid);

        if (!_zLevel.TryGetZNetwork(mapUid, out var network))
        {
            // No z-network around this map yet. Create one and make the current map depth 0.
            var created = _zLevel.CreateZNetwork();
            _meta.SetEntityName(created, $"Mapping z-Network: {mapName}");

            if (!_zLevel.TryAddMapsIntoZNetwork(created, new Dictionary<EntityUid, int> { { mapUid, 0 } }))
            {
                EntityManager.DeleteEntity(created.Owner);
                shell.WriteError($"Failed to register {EntityManager.ToPrettyString(mapUid)} as the base z-level.");
                return;
            }

            network = created;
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

        // Keep it paused like every other map loaded through the mapping z-network command. The grid is left
        // completely empty so the level below shows through while mapping an upper floor.
        var newMap = _map.CreateMap(out var newMapId, runMapInit: false);

        // Set the new map's entity name before adding components
        _meta.SetEntityName(newMap, $"{mapName} [{depth}]");

        // Carry over ambient light (if the source map has any) so the new level is not pitch black on maps
        // without their own light sources. Station maps lit by point lights are handled by projected lighting.
        if (EntityManager.TryGetComponent<MapLightComponent>(mapUid, out var sourceLight))
        {
            var newLight = EntityManager.EnsureComponent<MapLightComponent>(newMap);
            newLight.AmbientLightColor = sourceLight.AmbientLightColor;
            EntityManager.Dirty(newMap, newLight);
        }

        // Keep day/night cycle in sync with the source map so upper z-levels don't stay at default daylight.
        if (EntityManager.TryGetComponent<LightCycleComponent>(mapUid, out var sourceCycle))
        {
            var cycle = EntityManager.EnsureComponent<LightCycleComponent>(newMap);
            cycle.OriginalColor = sourceCycle.OriginalColor;
            cycle.Duration = sourceCycle.Duration;
            cycle.Offset = sourceCycle.Offset;
            cycle.Enabled = sourceCycle.Enabled;
            cycle.InitialOffset = sourceCycle.InitialOffset;
            cycle.MinLightLevel = sourceCycle.MinLightLevel;
            cycle.MaxLightLevel = sourceCycle.MaxLightLevel;
            cycle.ClipLight = sourceCycle.ClipLight;
            cycle.ClipLevel = sourceCycle.ClipLevel;
            cycle.MinLevel = sourceCycle.MinLevel;
            cycle.MaxLevel = sourceCycle.MaxLevel;
            EntityManager.Dirty(newMap, cycle);
        }

        // Store the tiles on a child grid instead of on the map entity itself. Real maps (box.yml and friends)
        // work the same way: the map root stays at the origin while its grid carries a non-zero world transform.
        var newGrid = _mapManager.CreateGridEntity(newMapId);

        // Align the new child grid with the tile grid of the level below. The offset must live on the child grid,
        // not on the map root: maps are root entities and moving them breaks ghost movement/input, while the grid
        // transform is exactly what loaded maps use to place their tiles.
        CopyGridTransform(mapUid, newGrid.Owner);

        if (!_zLevel.TryAddMapsIntoZNetwork(network.Value, new Dictionary<EntityUid, int> { { newMap, depth } }))
        {
            _map.DeleteMap(newMapId);
            shell.WriteError($"Failed to add the new map to the z-network at depth {depth}.");
            return;
        }

        // Left uninitialized and paused so it can be saved. Use znetwork-init to initialize and unfreeze later.
        _atmosphere.InheritAtmosphere(mapUid, newMap);

        shell.WriteLine($"Created empty z-level {depth} ({newMap}) above {EntityManager.ToPrettyString(mapUid)}.");
    }

    private void CopyGridTransform(EntityUid sourceMap, EntityUid targetGrid)
    {
        // The tiles of a level can live either on the map entity itself (grid-map style) or on a child grid
        // (box.yml style). Resolve whichever actually holds them, then copy its world transform onto the new grid.
        if (!_zLevel.TryGetZLevelGrid(sourceMap, null, out var sourceGridUid, out _))
            return;

        if (!EntityManager.TryGetComponent<TransformComponent>(sourceGridUid, out var sourceXform) ||
            !EntityManager.TryGetComponent<TransformComponent>(targetGrid, out _))
        {
            return;
        }

        var worldPos = _transform.GetWorldPosition(sourceXform);
        var worldRot = _transform.GetWorldRotation(sourceXform);
        _transform.SetWorldPositionRotation(targetGrid, worldPos, worldRot);
    }

    private string MetaDataName(EntityUid uid)
    {
        return EntityManager.TryGetComponent<MetaDataComponent>(uid, out var meta)
            ? meta.EntityName
            : uid.ToString();
    }
}
