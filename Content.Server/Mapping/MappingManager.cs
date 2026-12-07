using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.Server.Administration.Managers;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Administration;
using Content.Shared.Mapping;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Utility;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Content.Server.Mapping;

public sealed class MappingManager : IPostInjectInit
{
    [Dependency] private readonly IAdminManager _admin = default!;
    [Dependency] private readonly ILogManager _log = default!;
    [Dependency] private readonly IMapManager _map = default!;
    [Dependency] private readonly IServerNetManager _net = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IEntitySystemManager _systems = default!;
    [Dependency] private readonly ISerializationManager _serialization = default!;
    [Dependency] private readonly IResourceManager _resourceMan = default!;
    [Dependency] private readonly IEntityManager _ent = default!;

    private ISawmill _sawmill = default!;
    private ZStdCompressionContext _zstd = default!;

    private const string FavoritesPath = "/mapping_editor_favorites.yml";

    public void PostInject()
    {
        _net.RegisterNetMessage<MappingFavoritesSaveMessage>(OnMappingFavoritesSave);
        _net.RegisterNetMessage<MappingFavoritesLoadMessage>(OnMappingFavoritesLoad);
        _net.RegisterNetMessage<MappingFavoritesDataMessage>();

        _sawmill = _log.GetSawmill("mapping");

#if !FULL_RELEASE
        _net.RegisterNetMessage<MappingSaveMapMessage>(OnMappingSaveMap);
        _net.RegisterNetMessage<MappingSaveMapErrorMessage>();
        _net.RegisterNetMessage<MappingMapDataMessage>();

        _zstd = new ZStdCompressionContext();
#endif
    }

    private void OnMappingSaveMap(MappingSaveMapMessage message)
    {
#if !FULL_RELEASE
        try
        {
            if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
                !_admin.IsAdmin(session, true) ||
                !_admin.HasAdminFlag(session, AdminFlags.Host) ||
                session.AttachedEntity is not { } player)
            {
                return;
            }

            var mapId = _systems.GetEntitySystem<TransformSystem>().GetMapCoordinates(player).MapId;
            var mapEntity = _map.GetMapEntityIdOrThrow(mapId);
            var mapLoader = _systems.GetEntitySystem<MapLoaderSystem>();

            // If this map is part of a z-network, save the whole network server-side as a bundle
            // so it can be loaded back by mapping/loadmap.
            if (_ent.TryGetComponent<CMUZLevelMapComponent>(mapEntity, out var zMap) &&
                zMap.NetworkUid is { } networkUid &&
                _ent.TryGetComponent<CMUZLevelsNetworkComponent>(networkUid, out var network) &&
                network.ZLevels.Count > 1)
            {
                try
                {
                    SaveZNetworkBundleToServer(mapEntity, zMap, network, mapLoader);
                }
                catch (Exception e)
                {
                    _sawmill.Error($"Failed to save z-network bundle for {mapEntity}:\n{e}");
                }
            }

            // Always send the current map YAML back to the client for the normal file-dialog save.
            var yml = SerializeMapYaml(mapLoader, mapEntity);

            var msg = new MappingMapDataMessage()
            {
                Context = _zstd,
                Yml = yml
            };
            _net.ServerSendMessage(msg, message.MsgChannel);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Error saving map in mapping mode:\n{e}");
            var msg = new MappingSaveMapErrorMessage();
            _net.ServerSendMessage(msg, message.MsgChannel);
        }
#endif
    }

    private void SaveZNetworkBundleToServer(EntityUid currentMap, CMUZLevelMapComponent currentZMap, CMUZLevelsNetworkComponent network, MapLoaderSystem mapLoader)
    {
        var baseName = "znetwork";
        if (_ent.TryGetComponent<MetaDataComponent>(currentMap, out var meta) && !string.IsNullOrWhiteSpace(meta.EntityName))
            baseName = SanitizeFileName(meta.EntityName);

        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "znetwork";

        var dir = new ResPath($"/ZNetworkSaves/Mapping/{baseName}");
        _resourceMan.UserData.CreateDir(dir);

        var manifestLines = new List<string>
        {
            "version: 1",
            $"mainDepth: {currentZMap.Depth}",
            $"mainFile: \"{baseName}_z{currentZMap.Depth}.yml\"",
            "levels:"
        };

        foreach (var (depth, levelMapUid) in network.ZLevels.OrderBy(x => x.Key))
        {
            if (levelMapUid == null || !_ent.EntityExists(levelMapUid.Value))
                continue;
            if (!_ent.TryGetComponent<MapComponent>(levelMapUid.Value, out var mapComp))
                continue;

            var fileName = $"{baseName}_z{depth}.yml";
            var savePath = dir / fileName;

            // Mapping z-level maps may be initialized/paused; force save anyway.
            if (!mapLoader.TrySaveMap(mapComp.MapId, savePath))
            {
                _sawmill.Error($"Failed to save z-network level {depth} ({levelMapUid.Value}) to {savePath}");
                continue;
            }

            manifestLines.Add($"  - depth: {depth}");
            manifestLines.Add($"    file: \"{fileName}\"");
        }

        var manifestPath = dir / $"{baseName}.znetwork.yml";
        using (var writer = _resourceMan.UserData.OpenWriteText(manifestPath))
        {
            writer.Write(string.Join("\n", manifestLines) + "\n");
        }

        _sawmill.Info($"Saved z-network bundle for {ToPrettyStringSafe(currentMap)} to {dir}.");
    }

    private string ToPrettyStringSafe(EntityUid uid)
    {
        return _ent.ToPrettyString(uid);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim();
        // Avoid empty/very long names.
        if (cleaned.Length > 80)
            cleaned = cleaned[..80].Trim();
        return cleaned;
    }

    private static string SerializeMapYaml(MapLoaderSystem mapLoader, EntityUid mapEntity)
    {
        var (data, _) = mapLoader.SerializeEntitiesRecursive(new HashSet<EntityUid> { mapEntity });
        var document = new YamlDocument(data.ToYaml());
        var stream = new YamlStream { document };
        var writer = new StringWriter();
        stream.Save(new YamlMappingFix(new Emitter(writer)), false);
        return writer.ToString();
    }

    private void OnMappingFavoritesSave(MappingFavoritesSaveMessage message)
    {
        var mapping = new MappingDataNode();
        mapping.Add("prototypes", _serialization.WriteValue(message.PrototypeIDs, notNullableOverride: true));

        var path = new ResPath(FavoritesPath);
        using var writer = _resourceMan.UserData.OpenWriteText(path);
        var stream = new YamlStream {new(mapping.ToYaml())};
        stream.Save(new YamlMappingFix(new Emitter(writer)), false);
    }

    private void OnMappingFavoritesLoad(MappingFavoritesLoadMessage message)
    {
        var path = new ResPath(FavoritesPath);

        if (!_resourceMan.UserData.Exists(path))
            return;

        try
        {
            var reader = _resourceMan.UserData.OpenText(path);
            var documents = DataNodeParser.ParseYamlStream(reader).First();
            var mapping = (MappingDataNode) documents.Root;

            if (!mapping.TryGet("prototypes", out var prototypesNode))
                return;

            var ids = _serialization.Read<string[]>(prototypesNode, notNullableOverride: true).ToList();

            var msg = new MappingFavoritesDataMessage()
            {
                PrototypeIDs = ids,
            };
            _net.ServerSendMessage(msg, message.MsgChannel);
        }
        catch (Exception e)
        {
            _sawmill.Error("Failed to load user favorite objects: " + e);
        }
    }
}
