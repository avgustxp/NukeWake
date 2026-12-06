using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Maps;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Content.Shared.Light.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._CMU14.ZLevels.Mapping;

/// <summary>
/// Makes mapping/loadmap flows load z-level maps together with the base map.
/// Supports both GameMapPrototype-linked maps and sidecar ".znetwork.yml" manifests saved by mapping mode.
/// </summary>
public sealed class CMUZLevelMapLoadSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IResourceManager _resMan = default!;
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly CMUZLevelsSystem _zLevel = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MapLoadCommandEvent>(OnMapLoadCommand);
    }

    private void OnMapLoadCommand(MapLoadCommandEvent ev)
    {
        TryLoadZNetworkForLoadedMap(ev.Map.Owner, ev.Path, ev.DeserializationOptions, ev.Offset, ev.Rotation);
    }

    /// <summary>
    /// If the loaded map has z-network siblings (prototype or manifest), loads them and links them into one network.
    /// </summary>
    public bool TryLoadZNetworkForLoadedMap(
        EntityUid loadedMap,
        ResPath path,
        DeserializationOptions? options = null,
        Vector2? offset = null,
        Angle? rotation = null)
    {
        if (HasComp<CMUZLevelMapComponent>(loadedMap))
            return false;

        var opts = options ?? DeserializationOptions.Default;

        if (TryLoadFromPrototype(loadedMap, path, opts, offset, rotation))
            return true;

        return TryLoadFromManifest(loadedMap, path, opts, offset, rotation);
    }

    private bool TryLoadFromPrototype(
        EntityUid loadedMap,
        ResPath path,
        DeserializationOptions options,
        Vector2? offset,
        Angle? rotation)
    {
        var prototype = FindPrototype(path);
        if (prototype == null)
            return false;

        if (prototype.MapsAbove.Count == 0 && prototype.MapsBelow.Count == 0)
            return false;

        var loadedDepth = GetDepth(prototype, path);
        if (loadedDepth == null)
            return false;

        var maps = new Dictionary<EntityUid, int>
        {
            [loadedMap] = loadedDepth.Value
        };
        EntityManager.AddComponents(loadedMap, prototype.ZLevelsComponentOverrides);

        foreach (var (levelPath, depth) in EnumerateLevels(prototype))
        {
            if (PathsEqual(levelPath, path))
                continue;

            if (!_mapLoader.TryLoadMap(levelPath, out var mapEnt, out _, options, offset ?? Vector2.Zero, rotation ?? Angle.Zero))
            {
                Log.Error($"Failed to load z-level map {levelPath} at depth {depth} alongside {path}");
                continue;
            }

            maps[mapEnt.Value.Owner] = depth;
            EntityManager.AddComponents(mapEnt.Value.Owner, prototype.ZLevelsComponentOverrides);
        }

        var network = _zLevel.CreateZNetwork();
        _meta.SetEntityName(network, $"Z-Network: {prototype.MapName}");

        if (!_zLevel.TryAddMapsIntoZNetwork(network, maps))
        {
            Log.Error($"Failed to register maps loaded with {path} into a z-network.");
            return false;
        }

        SyncLightingFromBase(maps);

        foreach (var (map, depth) in maps)
        {
            var name = depth == 0 ? prototype.MapName : $"{prototype.MapName} [{depth}]";
            _meta.SetEntityName(map, name);
        }

        return true;
    }

    private bool TryLoadFromManifest(
        EntityUid loadedMap,
        ResPath path,
        DeserializationOptions options,
        Vector2? offset,
        Angle? rotation)
    {
        if (!TryReadManifest(path, out var manifestPath, out var mainDepth, out var levels) &&
            !TryReadManifestByEntityName(loadedMap, out manifestPath, out mainDepth, out levels))
        {
            return false;
        }

        if (levels.Count < 2)
            return false;

        // Determine which depth corresponds to the file that was actually loaded.
        var loadedDepth = ResolveLoadedDepth(path, manifestPath.Value, mainDepth, levels);
        if (loadedDepth == null)
        {
            Log.Warning($"Z-network manifest {manifestPath.Value} did not contain a level matching loaded map {path}.");
            return false;
        }

        var maps = new Dictionary<EntityUid, int>
        {
            [loadedMap] = loadedDepth.Value,
        };

        foreach (var (depth, file) in levels)
        {
            if (depth == loadedDepth.Value)
                continue;

            var levelPath = ResolveSiblingPath(manifestPath.Value, file);
            EntityUid? loadedLevel = null;

            if (_mapLoader.TryLoadMap(levelPath, out var mapEnt, out _, options, offset ?? Vector2.Zero, rotation ?? Angle.Zero))
            {
                loadedLevel = mapEnt.Value.Owner;
            }
            else
            {
                // Fallback for loose filesystem paths (e.g. maps saved outside mounted roots).
                var fsPath = levelPath.ToString();
                if (File.Exists(fsPath))
                {
                    try
                    {
                        using var stream = File.OpenRead(fsPath);
                        var loadOptions = new MapLoadOptions
                        {
                            DeserializationOptions = options,
                            Offset = offset ?? Vector2.Zero,
                            Rotation = rotation ?? Angle.Zero,
                        };

                        if (_mapLoader.TryLoadGeneric(stream, fsPath, out var result, loadOptions) &&
                            result.Maps.Count == 1)
                        {
                            loadedLevel = result.Maps.Single().Owner;
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Error($"Failed to load z-level map {levelPath} from filesystem: {e}");
                    }
                }
            }

            if (loadedLevel == null)
            {
                Log.Error($"Failed to load z-level map {levelPath} (depth {depth}) from manifest {manifestPath.Value}");
                continue;
            }

            maps[loadedLevel.Value] = depth;
        }

        if (maps.Count < 2)
            return false;

        var baseName = manifestPath.Value.FilenameWithoutExtension;
        if (baseName.EndsWith(".znetwork", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^".znetwork".Length];

        var network = _zLevel.CreateZNetwork();
        _meta.SetEntityName(network, $"Z-Network: {baseName}");

        if (!_zLevel.TryAddMapsIntoZNetwork(network, maps))
        {
            Log.Error($"Failed to register manifest z-network maps loaded with {path}.");
            return false;
        }

        SyncLightingFromBase(maps);

        foreach (var (map, depth) in maps)
        {
            _meta.SetEntityName(map, depth == 0 ? baseName : $"{baseName} [{depth}]");
        }

        return true;
    }

    private bool TryReadManifestByEntityName(
        EntityUid loadedMap,
        [NotNullWhen(true)] out ResPath? manifestPath,
        out int mainDepth,
        out List<(int Depth, string File)> levels)
    {
        manifestPath = null;
        mainDepth = 0;
        levels = new List<(int Depth, string File)>();

        if (!TryComp<MetaDataComponent>(loadedMap, out var meta) || string.IsNullOrWhiteSpace(meta.EntityName))
            return false;

        var sanitized = SanitizeFileName(meta.EntityName);
        if (string.IsNullOrWhiteSpace(sanitized))
            return false;

        var candidate = new ResPath($"/ZNetworkSaves/Mapping/{sanitized}/{sanitized}.znetwork.yml");
        if (!TryOpenText(candidate, out var text))
            return false;
        if (!TryParseManifest(text, out mainDepth, out levels))
            return false;

        manifestPath = candidate;
        return true;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim();
        if (cleaned.Length > 80)
            cleaned = cleaned[..80].Trim();
        return cleaned;
    }

    private bool TryReadManifest(
        ResPath loadedPath,
        [NotNullWhen(true)] out ResPath? manifestPath,
        out int mainDepth,
        out List<(int Depth, string File)> levels)
    {
        manifestPath = null;
        mainDepth = 0;
        levels = new List<(int Depth, string File)>();

        foreach (var candidate in GetManifestCandidates(loadedPath))
        {
            if (!TryOpenText(candidate, out var text))
                continue;

            if (!TryParseManifest(text, out mainDepth, out levels))
                continue;

            manifestPath = candidate;
            return true;
        }

        // Fallback: look for server-side bundles saved by MappingManager.
        foreach (var candidate in GetSavedBundleManifestCandidates(loadedPath))
        {
            if (!TryOpenText(candidate, out var text))
                continue;

            if (!TryParseManifest(text, out mainDepth, out levels))
                continue;

            // Accept only manifests that actually reference this file name (or contain the loaded depth).
            var loadedName = loadedPath.Filename;
            var matches = levels.Any(l =>
                string.Equals(new ResPath(l.File).Filename, loadedName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(new ResPath(l.File).Filename, loadedPath.FilenameWithoutExtension + loadedPath.Extension, StringComparison.OrdinalIgnoreCase));

            if (!matches)
            {
                // Also accept if the bundle base name matches the loaded file base name.
                var baseName = candidate.FilenameWithoutExtension;
                if (baseName.EndsWith(".znetwork", StringComparison.OrdinalIgnoreCase))
                    baseName = baseName[..^".znetwork".Length];

                matches = string.Equals(baseName, loadedPath.FilenameWithoutExtension, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(baseName, StripDepthSuffix(loadedPath.FilenameWithoutExtension), StringComparison.OrdinalIgnoreCase);
            }

            if (!matches)
                continue;

            manifestPath = candidate;
            return true;
        }

        return false;
    }

    private IEnumerable<ResPath> GetSavedBundleManifestCandidates(ResPath loadedPath)
    {
        var results = new List<ResPath>();
        var roots = new[]
        {
            new ResPath("/ZNetworkSaves/Mapping"),
            new ResPath("/ZNetworkSaves"),
        };

        foreach (var root in roots)
        {
            try
            {
                if (!_resMan.UserData.Exists(root))
                    continue;

                var patternBase = root.ToString().TrimEnd('/');
                foreach (var file in _resMan.UserData.Find($"{patternBase}/**/*.znetwork.yml").files)
                {
                    results.Add(file);
                }

                foreach (var file in _resMan.UserData.Find($"{patternBase}/**/network-registration.yml").files)
                {
                    results.Add(file);
                }
            }
            catch
            {
                // Ignore scan errors.
            }
        }

        return results;
    }

    private IEnumerable<ResPath> GetManifestCandidates(ResPath loadedPath)
    {
        var name = loadedPath.Filename;
        var dir = loadedPath.Directory;

        // Direct: file.znetwork.yml for file.yml
        var baseName = loadedPath.FilenameWithoutExtension;
        yield return dir / $"{baseName}.znetwork.yml";

        // If loading a sibling like mymap_z1.yml, also try mymap.znetwork.yml.
        var stripped = StripDepthSuffix(baseName);
        if (!string.Equals(stripped, baseName, StringComparison.Ordinal))
            yield return dir / $"{stripped}.znetwork.yml";

        // Legacy/command bundle format from znetwork-save.
        yield return dir / "network-registration.yml";

        // If the manifest itself was passed somehow.
        if (name.EndsWith(".znetwork.yml", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("network-registration.yml", StringComparison.OrdinalIgnoreCase))
        {
            yield return loadedPath;
        }
    }

    private static string StripDepthSuffix(string name)
    {
        // Matches our generated suffix "_z<depth>" (e.g. _z1, _z-1).
        var idx = name.LastIndexOf("_z", StringComparison.OrdinalIgnoreCase);
        if (idx < 0 || idx == name.Length - 2)
            return name;

        var suffix = name[(idx + 2)..];
        if (int.TryParse(suffix, out _))
            return name[..idx];

        return name;
    }

    private bool TryOpenText(ResPath path, [NotNullWhen(true)] out string? text)
    {
        text = null;
        try
        {
            if (_resMan.UserData.Exists(path))
            {
                using var reader = _resMan.UserData.OpenText(path);
                text = reader.ReadToEnd();
                return true;
            }

            if (_resMan.TryContentFileRead(path, out var stream))
            {
                using (stream)
                using (var reader = new StreamReader(stream))
                {
                    text = reader.ReadToEnd();
                }

                return true;
            }

            // Fallback for absolute/loose filesystem paths (e.g. mapping saves outside mounted roots).
            var fsPath = path.ToString();
            if (File.Exists(fsPath))
            {
                text = File.ReadAllText(fsPath);
                return true;
            }
        }
        catch (Exception e)
        {
            Log.Debug($"Failed to read z-network manifest candidate {path}: {e.Message}");
        }

        return false;
    }

    private static bool TryParseManifest(string text, out int mainDepth, out List<(int Depth, string File)> levels)
    {
        mainDepth = 0;
        levels = new List<(int Depth, string File)>();

        int? currentDepth = null;
        string? currentFile = null;

        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("mainDepth:", StringComparison.OrdinalIgnoreCase))
            {
                var raw = trimmed["mainDepth:".Length..].Trim();
                if (int.TryParse(raw, out var md))
                    mainDepth = md;
                continue;
            }

            if (trimmed.StartsWith("- depth:", StringComparison.OrdinalIgnoreCase))
            {
                FlushLevel(levels, ref currentDepth, ref currentFile);
                var raw = trimmed["- depth:".Length..].Trim();
                if (int.TryParse(raw, out var d))
                    currentDepth = d;
                continue;
            }

            if (trimmed.StartsWith("- path:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("- file:", StringComparison.OrdinalIgnoreCase))
            {
                FlushLevel(levels, ref currentDepth, ref currentFile);
                var sep = trimmed.IndexOf(':');
                if (sep >= 0)
                    currentFile = trimmed[(sep + 1)..].Trim().Trim('"');
                continue;
            }

            if (trimmed.StartsWith("depth:", StringComparison.OrdinalIgnoreCase) && !trimmed.StartsWith("mainDepth:", StringComparison.OrdinalIgnoreCase))
            {
                // tolerate "depth:" without list dash in weird formatting
                var raw = trimmed["depth:".Length..].Trim();
                if (int.TryParse(raw, out var d))
                    currentDepth = d;
                continue;
            }

            if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                currentFile = trimmed["file:".Length..].Trim().Trim('"');
            }
            else if (trimmed.StartsWith("path:", StringComparison.OrdinalIgnoreCase))
            {
                // Legacy znetwork-save format: "Path: ..."
                currentFile = trimmed["path:".Length..].Trim().Trim('"');
            }
        }

        FlushLevel(levels, ref currentDepth, ref currentFile);
        return levels.Count > 0;
    }

    private static void FlushLevel(List<(int Depth, string File)> levels, ref int? depth, ref string? file)
    {
        if (depth != null && !string.IsNullOrWhiteSpace(file))
            levels.Add((depth.Value, file));

        depth = null;
        file = null;
    }

    private static int? ResolveLoadedDepth(ResPath loadedPath, ResPath manifestPath, int mainDepth, List<(int Depth, string File)> levels)
    {
        var loadedName = loadedPath.Filename;

        foreach (var (depth, file) in levels)
        {
            var fileName = new ResPath(file).Filename;
            if (string.Equals(fileName, loadedName, StringComparison.OrdinalIgnoreCase))
                return depth;

            // Also match by full resolved path equivalence.
            var resolved = ResolveSiblingPath(manifestPath, file);
            if (PathsEqual(resolved, loadedPath))
                return depth;
        }

        // Fallback: if we loaded the "main" file name convention, use mainDepth.
        var baseName = manifestPath.FilenameWithoutExtension;
        if (baseName.EndsWith(".znetwork", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^".znetwork".Length];

        if (string.Equals(loadedPath.FilenameWithoutExtension, baseName, StringComparison.OrdinalIgnoreCase))
            return mainDepth;

        // Last fallback: exact _z{depth} suffix.
        var stripped = StripDepthSuffix(loadedPath.FilenameWithoutExtension);
        if (!string.Equals(stripped, loadedPath.FilenameWithoutExtension, StringComparison.Ordinal))
        {
            var suffix = loadedPath.FilenameWithoutExtension[(stripped.Length + 2)..];
            if (int.TryParse(suffix, out var d))
                return d;
        }

        return null;
    }

    private static ResPath ResolveSiblingPath(ResPath manifestPath, string file)
    {
        // Manifest stores file names relative to the manifest directory.
        if (file.StartsWith("/", StringComparison.Ordinal) || file.Contains(":"))
            return new ResPath(file);

        return manifestPath.Directory / file;
    }

    private void SyncLightingFromBase(Dictionary<EntityUid, int> maps)
    {
        EntityUid? source = null;
        foreach (var (uid, depth) in maps)
        {
            if (depth == 0)
            {
                source = uid;
                break;
            }
        }

        if (source == null)
            return;

        foreach (var (uid, depth) in maps)
        {
            if (uid == source.Value)
                continue;

            // Copy the actual ambient light color. In paused mapping the light cycle may not tick on the
            // newly loaded upper map, so syncing the current ambient color is the reliable visual fix.
            if (TryComp<MapLightComponent>(source.Value, out var srcLight))
            {
                var dstLight = EnsureComp<MapLightComponent>(uid);
                dstLight.AmbientLightColor = srcLight.AmbientLightColor;
                Dirty(uid, dstLight);
            }
        }
    }

    private GameMapPrototype? FindPrototype(ResPath path)
    {
        foreach (var prototype in _proto.EnumeratePrototypes<GameMapPrototype>())
        {
            if (EnumerateLevels(prototype).Any(level => PathsEqual(level.Path, path)))
                return prototype;
        }

        return null;
    }

    private static int? GetDepth(GameMapPrototype prototype, ResPath path)
    {
        foreach (var (levelPath, depth) in EnumerateLevels(prototype))
        {
            if (PathsEqual(levelPath, path))
                return depth;
        }

        return null;
    }

    private static IEnumerable<(ResPath Path, int Depth)> EnumerateLevels(GameMapPrototype prototype)
    {
        yield return (prototype.MapPath, 0);

        var belowCount = prototype.MapsBelow.Count;
        for (var i = 0; i < belowCount; i++)
            yield return (prototype.MapsBelow[i], i - belowCount);

        for (var i = 0; i < prototype.MapsAbove.Count; i++)
            yield return (prototype.MapsAbove[i], i + 1);
    }

    private static bool PathsEqual(ResPath a, ResPath b)
        => string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase);

    private static string NormalizePath(ResPath path)
        => path.ToString().Replace('\\', '/').TrimStart('/');
}
