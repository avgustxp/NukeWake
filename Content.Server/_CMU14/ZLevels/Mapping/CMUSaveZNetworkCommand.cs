using System;
using Content.Server.Administration;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server._CMU14.ZLevels.Mapping;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUSaveZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private IResourceManager _resMan = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    public override string Command => "znetwork-save";
    public override string Description => "Save all zNetwork maps to default server folder";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
        {
            var options = new List<CompletionOption>();
            var query = _entities.EntityQueryEnumerator<CMUZLevelsNetworkComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out _, out var meta))
            {
                options.Add(new CompletionOption(_entities.GetNetEntity(uid).ToString(), meta.EntityName));
            }
            return CompletionResult.FromHintOptions(options, "zNetwork net entity");
        }
        if (args.Length == 2)
        {
            return CompletionResult.FromHint("ZNetwork name (for example: `Dev`)");
        }
        return CompletionResult.Empty;
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2)
        {
            shell.WriteError("Wrong arguments count.");
            return;
        }

        // get the target
        EntityUid? target;

        if (!NetEntity.TryParse(args[0], out var targetNet) ||
            !_entities.TryGetEntity(targetNet, out target))
        {
            shell.WriteError($"Unable to find entity {args[0]}");
            return;
        }

        if (!_entities.TryGetComponent<CMUZLevelsNetworkComponent>(target, out var levelComp))
        {
            shell.WriteError($"Target entity doesnt have CMUZLevelsNetworkComponent {args[0]}");
            return;
        }

        foreach (var (depth, mapUid) in levelComp.ZLevels)
        {
            if (!_entities.TryGetComponent<MapComponent>(mapUid, out var mapComp))
            {
                shell.WriteError($"Map entity {mapUid} doesnt have MapComponent.");
                continue;
            }

            var mapId = mapComp.MapId;

            // no saving null space
            if (mapId == MapId.Nullspace)
                return;

            if (!_map.MapExists(mapId))
            {
                shell.WriteError($"Map {mapId} doesnt exist!");
                return;
            }

            // Mapping z-levels are initialized when they are created (so their grids get MapInit-driven
            // components), but they still need to be saved. Unlike the plain savemap command we always allow
            // this, otherwise every level above the base one is silently skipped.
            if (_map.IsInitialized(mapId))
                shell.WriteLine($"Map {mapId} is initialized, saving it as a post-map-init map.");

            var savePath = new ResPath($"/ZNetworkSaves/{args[1]}/{args[1]}{depth}.yml");
            shell.WriteLine(Loc.GetString("cmd-savemap-attempt", ("mapId", mapId), ("path", savePath)));
            if (_mapLoader.TrySaveMap(mapId, savePath))
            {
                shell.WriteLine(Loc.GetString("cmd-savemap-success"));
            }
            else
            {
                shell.WriteError(Loc.GetString("cmd-savemap-error"));
            }
        }

        // Save a registration file so that znetwork-mapping can reload saved z-levels
        // alongside the base map prototype. The registration links the base map name to
        // the saved z-level paths and their depths.
        try
        {
            if (!levelComp.ZLevels.TryGetValue(0, out var baseMapUid) || baseMapUid == null)
                return;

            var baseMapName = EntityManager.GetComponent<MetaDataComponent>(baseMapUid.Value).EntityName;
            var regDir = new ResPath($"/ZNetworkSaves/{args[1]}");
            _resMan.UserData.CreateDir(regDir);
            var regPath = new ResPath($"/ZNetworkSaves/{args[1]}/network-registration.yml");

            using var writer = _resMan.UserData.OpenWriteText(regPath);
            writer.WriteLine($"BaseMapName: {baseMapName}");
            writer.WriteLine("Levels:");
            foreach (var (depth, mapUid) in levelComp.ZLevels)
            {
                if (!_entities.TryGetComponent<MapComponent>(mapUid, out var mapComp))
                    continue;
                if (mapComp.MapId == MapId.Nullspace)
                    continue;
                writer.WriteLine($"  - Path: \"/ZNetworkSaves/{args[1]}/{args[1]}{depth}.yml\"");
                writer.WriteLine($"    Depth: {depth}");
            }

            shell.WriteLine($"Saved z-network registration to {regPath}.");
        }
        catch (Exception e)
        {
            shell.WriteError($"Failed to save z-network registration: {e.Message}");
        }
    }
}
