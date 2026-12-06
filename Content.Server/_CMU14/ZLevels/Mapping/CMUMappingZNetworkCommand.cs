using System;
using System.Collections.Generic;
using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Maps;
using Content.Shared.Administration;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._CMU14.ZLevels.Mapping;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUMappingZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private CMUZLevelsSystem _zLevel = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private IResourceManager _resMan = default!;

    public override string Command => "znetwork-mapping";
    public override string Description => "Load existed game map prototype as ZNetwork for mapping";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        var options = new List<CompletionOption>();
        var seen = new HashSet<string>();

        // Show maps that have z-levels defined in their prototype.
        foreach (var map in _proto.EnumeratePrototypes<GameMapPrototype>())
        {
            if ((map.MapsAbove.Count > 0 || map.MapsBelow.Count > 0) && seen.Add(map.ID))
                options.Add(new CompletionOption(map.ID, map.MapName));
        }

        // Also show previously saved z-networks (folders in /ZNetworkSaves/).
        try
        {
            var (_, regDirs) = _resMan.UserData.Find("*", false);
            foreach (var dir in regDirs)
            {
                var regPath = new ResPath($"{dir}/network-registration.yml");
                if (!_resMan.UserData.Exists(regPath))
                    continue;

                var dirName = dir.ToString().TrimStart('/');
                if (!seen.Add(dirName))
                    continue;

                options.Add(new CompletionOption(dirName, dirName));
            }
        }
        catch
        {
            // Ignore errors during completion enumeration.
        }

        return CompletionResult.FromHintOptions(options, "GameMapPrototype or saved z-network name");
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length != 1)
        {
            shell.WriteError("Wrong arguments count.");
            return;
        }

        var network = _zLevel.CreateZNetwork();
        var dict = new Dictionary<EntityUid, int>();
        var createdMaps = new List<MapId>();
        var opts = new DeserializationOptions { StoreYamlUids = true };
        Entity<MapComponent>? defaultMapEnt = default;
        string baseMapName;

        // Check if args[0] is a saved z-network name (directory in /ZNetworkSaves/).
        var regPath = new ResPath($"/ZNetworkSaves/{args[0]}/network-registration.yml");

        if (_resMan.UserData.Exists(regPath))
        {
            // --- Load from saved z-network ---
            string? regBaseMapName = null;
            var savedLevels = new List<(string Path, int Depth)>();
            string? currentPath = null;

            using var reader = _resMan.UserData.OpenText(regPath);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("BaseMapName:"))
                {
                    regBaseMapName = trimmed["BaseMapName:".Length..].Trim();
                }
                else if (trimmed.StartsWith("- Path:"))
                {
                    currentPath = trimmed["- Path:".Length..].Trim().Trim('"');
                }
                else if (trimmed.StartsWith("Depth:") && currentPath != null)
                {
                    if (int.TryParse(trimmed["Depth:".Length..].Trim(), out var parsedDepth))
                        savedLevels.Add((currentPath, parsedDepth));
                    currentPath = null;
                }
            }

            if (regBaseMapName == null)
            {
                shell.WriteError($"Invalid registration file {regPath}.");
                return;
            }

            baseMapName = regBaseMapName;
            _meta.SetEntityName(network, baseMapName);

            // Sort levels by depth so depth 0 is loaded first.
            savedLevels.Sort((a, b) => a.Depth.CompareTo(b.Depth));

            foreach (var (path, depth) in savedLevels)
            {
                var mapPath = new ResPath(path);
                if (!_mapLoader.TryLoadMap(mapPath, out var mapEnt, out _, opts))
                {
                    shell.WriteError($"Failed to load saved map {path} at depth {depth}!");
                    foreach (var mapId in createdMaps)
                        _map.DeleteMap(mapId);
                    return;
                }

                dict.Add(mapEnt.Value, depth);
                createdMaps.Add(mapEnt.Value.Comp.MapId);
                _meta.SetEntityName(mapEnt.Value, $"{baseMapName} [{depth}]");

                if (depth == 0)
                    defaultMapEnt = mapEnt.Value;

                shell.WriteLine($"Loaded saved map {path} at depth {depth}.");
            }

            if (defaultMapEnt == null)
            {
                shell.WriteError($"No depth-0 map found in {regPath}.");
                foreach (var mapId in createdMaps)
                    _map.DeleteMap(mapId);
                return;
            }

            var baseMapEnt = defaultMapEnt.Value;

            if (!_zLevel.TryAddMapsIntoZNetwork(network, dict))
            {
                shell.WriteError($"Failed to create zNetwork from loaded maps!");
                foreach (var mapId in createdMaps)
                    _map.DeleteMap(mapId);
                return;
            }

            // Maps successfully created. run misc helpful mapping commands.
            if (player.AttachedEntity is { Valid: true } attachedEnt &&
                (EntityManager.GetComponent<MetaDataComponent>(attachedEnt).EntityPrototype?.ID != GameTicker.AdminObserverPrototypeName))
            {
                shell.ExecuteCommand("aghost");
            }

            // don't interrupt mapping with events or auto-shuttle
            shell.ExecuteCommand("changecvar events.enabled false");
            shell.ExecuteCommand("changecvar shuttle.auto_call_time 0");

            //TODO: Autosaves

            shell.ExecuteCommand($"tp 0 0 {baseMapEnt.Comp.MapId}");
            shell.RemoteExecuteCommand("mappingclientsidesetup");
            foreach (var mapId in createdMaps)
            {
                DebugTools.Assert(_map.IsPaused(mapId));
            }

            return;
        }

        // --- Load from GameMapPrototype ---
        if (!_proto.Resolve<GameMapPrototype>(args[0], out var mapProto))
        {
            shell.WriteError($"Unknown GameMapPrototype {args[0]}");
            return;
        }

        baseMapName = $"Mapping {mapProto.MapName}";
        _meta.SetEntityName(network, baseMapName);

        //Load default map
        if (!_mapLoader.TryLoadMap(mapProto.MapPath, out defaultMapEnt, out _, opts))
        {
            shell.WriteError($"Failed to load default zNetwork map: {mapProto.MapPath.ToString()}!");
            return;
        }
        dict.Add(defaultMapEnt.Value, 0);
        createdMaps.Add(defaultMapEnt.Value.Comp.MapId);
        _meta.SetEntityName(defaultMapEnt.Value, $"Mapping {mapProto.MapName}");

        //Loading maps below first
        var protoDepth = mapProto.MapsBelow.Count * -1;
        foreach (var path in mapProto.MapsBelow)
        {
            if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _, opts))
            {
                shell.WriteError($"Failed to load zNetwork map (depth {protoDepth}): {path.ToString()}!");
                return;
            }

            dict.Add(mapEnt.Value, protoDepth);
            createdMaps.Add(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"Mapping {mapProto.MapName} [{protoDepth}]");
            protoDepth++;
        }

        protoDepth = 1;
        foreach (var path in mapProto.MapsAbove)
        {
            if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _, opts))
            {
                shell.WriteError($"Failed to load zNetwork map (depth {protoDepth}): {path.ToString()}!");
                return;
            }

            dict.Add(mapEnt.Value, protoDepth);
            createdMaps.Add(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"Mapping {mapProto.MapName} [{protoDepth}]");
            protoDepth++;
        }

        //Was the maps actually created or did it fail somehow?
        var success = true;
        foreach (var mapId in createdMaps)
        {
            if (!_map.MapExists(mapId))
            {
                success = false;
                shell.WriteError($"For some reason some maps dont exist after loading! MapId: {mapId}");
            }
        }

        if (!_zLevel.TryAddMapsIntoZNetwork(network, dict))
        {
            shell.WriteError($"Failed to create zNetwork from loaded maps!");
            return;
        }
        //Maps successfully created. run misc helpful mapping commands
        if (player.AttachedEntity is { Valid: true } playerEntity &&
            (EntityManager.GetComponent<MetaDataComponent>(playerEntity).EntityPrototype?.ID != GameTicker.AdminObserverPrototypeName))
        {
            shell.ExecuteCommand("aghost");
        }

        // don't interrupt mapping with events or auto-shuttle
        shell.ExecuteCommand("changecvar events.enabled false");
        shell.ExecuteCommand("changecvar shuttle.auto_call_time 0");

        //TODO: Autosaves

        shell.ExecuteCommand($"tp 0 0 {defaultMapEnt.Value.Comp.MapId}");
        shell.RemoteExecuteCommand("mappingclientsidesetup");
        foreach (var mapId in createdMaps)
        {
            DebugTools.Assert(_map.IsPaused(mapId));
        }
    }
}
