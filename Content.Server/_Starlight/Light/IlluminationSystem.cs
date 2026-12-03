using System.Numerics;
using Content.Shared._Starlight.Light;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Starlight.Light;

/// <summary>
/// Minimal server illumination query implementation adapted for NukeWake's current RT.
/// Full light-mask/occluder-tree parity can be added later if gameplay systems need it.
/// </summary>
public sealed partial class IlluminationSystem : SharedIlluminationSystem
{
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    private EntityQuery<PointLightComponent> _lightQuery;
    private EntityQuery<MapLightComponent> _mapLightQuery;

    public override void Initialize()
    {
        base.Initialize();
        _lightQuery = GetEntityQuery<PointLightComponent>();
        _mapLightQuery = GetEntityQuery<MapLightComponent>();
    }

    public override void GetLightSources(MapCoordinates point, List<LightContribution> results, IlluminationQuery query = default)
    {
        results.Clear();
        if (point.MapId == MapId.Nullspace)
            return;

        foreach (var ent in _lookup.GetEntitiesInRange(point, 32f))
        {
            if (!_lightQuery.TryComp(ent, out var light) || !light.Enabled)
                continue;
            if (query.Ignore != null && query.Ignore(ent))
                continue;

            var xform = Transform(ent);
            if (xform.MapID != point.MapId)
                continue;

            var lightPos = _xform.GetWorldPosition(xform);
            var delta = point.Position - lightPos;
            var dist = delta.Length();
            var radius = light.Radius;
            if (dist > radius)
                continue;

            var intensity = dist <= 0f ? 1f : MathF.Max(0f, 1f - (dist / radius));
            intensity *= light.Energy;
            results.Add(new LightContribution((ent, light, xform), lightPos, dist, radius, 1f, intensity));
        }
    }

    public override void GetLightSources(EntityUid uid, List<LightContribution> results, IlluminationQuery query = default)
    {
        var xform = Transform(uid);
        GetLightSources(new MapCoordinates(_xform.GetWorldPosition(xform), xform.MapID), results, query);
    }

    public override void GetLightsInRange(MapCoordinates center, float range, List<Entity<SharedPointLightComponent, TransformComponent>> results)
    {
        results.Clear();
        if (center.MapId == MapId.Nullspace)
            return;

        foreach (var ent in _lookup.GetEntitiesInRange(center, range))
        {
            if (!_lightQuery.TryComp(ent, out var light) || !light.Enabled)
                continue;
            var xform = Transform(ent);
            if (xform.MapID != center.MapId)
                continue;
            results.Add((ent, light, xform));
        }
    }

    public override bool TryGetLightColor(MapCoordinates point, out Color color, IlluminationQuery query = default)
    {
        color = Color.Black;
        if (point.MapId == MapId.Nullspace)
            return false;

        var found = false;
        var acc = Vector3.Zero;
        foreach (var ent in _lookup.GetEntitiesInRange(point, 32f))
        {
            if (!_lightQuery.TryComp(ent, out var light) || !light.Enabled)
                continue;
            if (query.Ignore != null && query.Ignore(ent))
                continue;

            var xform = Transform(ent);
            if (xform.MapID != point.MapId)
                continue;

            var lightPos = _xform.GetWorldPosition(xform);
            var dist = (point.Position - lightPos).Length();
            var radius = light.Radius;
            if (dist > radius)
                continue;

            var intensity = dist <= 0f ? 1f : MathF.Max(0f, 1f - (dist / radius));
            intensity *= light.Energy;
            acc += new Vector3(light.Color.R, light.Color.G, light.Color.B) * intensity;
            found = true;
        }

        if (!query.IgnoreAmbient && _map.TryGetMap(point.MapId, out var mapUid) && _mapLightQuery.TryComp(mapUid, out var mapLight))
        {
            acc += new Vector3(mapLight.AmbientLightColor.R, mapLight.AmbientLightColor.G, mapLight.AmbientLightColor.B);
            found = true;
        }

        if (!found)
            return false;

        color = new Color(MathF.Max(0f, acc.X), MathF.Max(0f, acc.Y), MathF.Max(0f, acc.Z));
        return true;
    }

    public override bool TryGetLightColor(EntityUid uid, out Color color, IlluminationQuery query = default)
    {
        var xform = Transform(uid);
        return TryGetLightColor(new MapCoordinates(_xform.GetWorldPosition(xform), xform.MapID), out color, query);
    }
}
