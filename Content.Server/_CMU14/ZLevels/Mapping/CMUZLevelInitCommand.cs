using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Server._CMU14.ZLevels.Mapping;

/// <summary>
///     Initializes and unfreezes a paused z-level map so it becomes fully playable.
///     Usage: znetwork-init <map ID>   or   znetwork-init (for the current map)
/// </summary>
[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUZLevelInitCommand : LocalizedEntityCommands
{
    [Dependency] private MapSystem _mapSystem = default!;

    public override string Command => "znetwork-init";
    public override string Description => "Initializes and unfreezes a paused z-level map. Usage: znetwork-init [map ID]";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError("Cannot run command from server console.");
            return;
        }

        MapId mapId;

        if (args.Length >= 1)
        {
            if (!int.TryParse(args[0], out var mapIdInt))
            {
                shell.WriteError($"Invalid map ID: {args[0]}");
                return;
            }

            mapId = new MapId(mapIdInt);
        }
        else
        {
            // Use the player's current map
            if (player.AttachedEntity is not { Valid: true } playerEnt)
            {
                shell.WriteError("You have no attached entity.");
                return;
            }

            if (!EntityManager.TryGetComponent<TransformComponent>(playerEnt, out var xform) ||
                xform.MapUid is not { } currentMapUid)
            {
                shell.WriteError("Could not resolve your current map.");
                return;
            }

            mapId = xform.MapID;
        }

        if (!_mapSystem.MapExists(mapId))
        {
            shell.WriteError($"Map {mapId} does not exist.");
            return;
        }

        var mapUid = _mapSystem.GetMap(mapId);

        // Initialize the map if not yet initialized
        if (!_mapSystem.IsInitialized(mapId))
        {
            _mapSystem.InitializeMap(mapId, unpause: false);
        }

        // Unpause the map and all its entities
        _mapSystem.SetPaused(mapId, false);

        shell.WriteLine($"Map {mapId} initialized and unpaused.");
    }
}