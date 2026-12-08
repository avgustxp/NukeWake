using System.Linq;
using System.Numerics;
using Content.Server.Decals;
using Content.Shared.Decals;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Nuclear14.Spawners;

public sealed class N14FloraSpawnerSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly DecalSystem _decals = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<N14FloraSpawnerComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<N14FloraSpawnerComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Spawned)
            return;

        ent.Comp.Spawned = true;

        try
        {
            Generate(ent);
        }
        catch (Exception e)
        {
            Log.Error($"Failed to generate N14 flora for {ToPrettyString(ent)}: {e}");
        }

        if (ent.Comp.DeleteAfterSpawn && !TerminatingOrDeleted(ent) && Exists(ent))
            QueueDel(ent);
    }

    private void Generate(Entity<N14FloraSpawnerComponent> ent)
    {
        var comp = ent.Comp;
        var origin = Transform(ent).Coordinates;

        var trees = FilterExisting(comp.TreePrototypes, ent);
        var rocks = FilterExisting(comp.RockPrototypes, ent);
        var misc = FilterExisting(comp.MiscPrototypes, ent);

        var scatterDecals = ResolveDecals(comp);
        var grassDecals = FilterExistingDecals(comp.ClusterDecals);

        var occupied = new List<Vector2>();
        var entityPoints = new List<Vector2>();

        SpawnEntities(ent, origin, trees, _random.Next(comp.MinTrees, comp.MaxTrees + 1), comp.Radius, occupied, entityPoints, forceSouth: true);
        SpawnEntities(ent, origin, rocks, _random.Next(comp.MinRocks, comp.MaxRocks + 1), comp.Radius, occupied, entityPoints, forceSouth: false);
        SpawnEntities(ent, origin, misc, _random.Next(comp.MinMisc, comp.MaxMisc + 1), comp.Radius, occupied, entityPoints, forceSouth: false);

        // Decals must appear around trees/rocks.
        foreach (var point in entityPoints)
        {
            var count = _random.Next(comp.MinDecalsAroundEntity, comp.MaxDecalsAroundEntity + 1);
            for (var i = 0; i < count; i++)
            {
                var decalId = PickDecal(scatterDecals, grassDecals);
                if (decalId == null)
                    break;

                var offset = RandomOffset(comp.Radius * 0.35f, 0.3f);
                TryPlaceDecal(origin.Offset(point + offset), decalId);
            }
        }

        // Grass clusters: ForgeDesertGrass* should often spawn next to each other.
        var clusterCount = _random.Next(comp.MinGrassClusters, comp.MaxGrassClusters + 1);
        for (var c = 0; c < clusterCount; c++)
        {
            if (grassDecals.Count == 0)
                break;

            var center = RandomOffset(comp.Radius, 0.2f);
            var perCluster = _random.Next(comp.MinGrassPerCluster, comp.MaxGrassPerCluster + 1);
            for (var i = 0; i < perCluster; i++)
            {
                var decalId = _random.Pick(grassDecals);
                var offset = center + RandomOffset(0.9f, 0.05f);
                TryPlaceDecal(origin.Offset(offset), decalId);
            }
        }

        // Scatter remaining decals.
        var scatterCount = _random.Next(comp.MinScatterDecals, comp.MaxScatterDecals + 1);
        for (var i = 0; i < scatterCount; i++)
        {
            var decalId = PickDecal(scatterDecals, grassDecals);
            if (decalId == null)
                break;

            TryPlaceDecal(origin.Offset(RandomOffset(comp.Radius, 0.0f)), decalId);
        }
    }

    private void SpawnEntities(
        Entity<N14FloraSpawnerComponent> ent,
        EntityCoordinates origin,
        List<EntProtoId> prototypes,
        int count,
        float radius,
        List<Vector2> occupied,
        List<Vector2> entityPoints,
        bool forceSouth)
    {
        if (prototypes.Count == 0 || count <= 0)
            return;

        for (var i = 0; i < count; i++)
        {
            var pos = FindFreePoint(radius, occupied, 1.2f);
            occupied.Add(pos);
            entityPoints.Add(pos);

            var proto = _random.Pick(prototypes);
            try
            {
                var spawned = EntityManager.SpawnEntity(proto, origin.Offset(pos));
                if (forceSouth)
                    _transform.SetLocalRotation(spawned, Angle.FromDegrees(180));
            }
            catch (Exception e)
            {
                Log.Warning($"N14 flora generator {ToPrettyString(ent)} failed to spawn '{proto}': {e}");
            }
        }
    }

    private Vector2 FindFreePoint(float radius, List<Vector2> occupied, float minDistance)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var candidate = RandomOffset(radius, 0.2f);
            var ok = true;
            foreach (var existing in occupied)
            {
                if ((existing - candidate).LengthSquared() < minDistance * minDistance)
                {
                    ok = false;
                    break;
                }
            }

            if (ok)
                return candidate;
        }

        return RandomOffset(radius, 0.2f);
    }

    private string? PickDecal(List<string> scatterDecals, List<string> grassDecals)
    {
        if (scatterDecals.Count == 0 && grassDecals.Count == 0)
            return null;

        // Keep grass somewhat common but not exclusive.
        if (grassDecals.Count > 0 && (scatterDecals.Count == 0 || _random.Prob(0.35f)))
            return _random.Pick(grassDecals);

        if (scatterDecals.Count > 0)
            return _random.Pick(scatterDecals);

        return _random.Pick(grassDecals);
    }

    private void TryPlaceDecal(EntityCoordinates coords, string decalId)
    {
        // No tile snap / no centering: coordinates already have fractional offsets.
        if (!_proto.HasIndex<DecalPrototype>(decalId))
            return;

        _decals.TryAddDecal(decalId, coords, out _, cleanable: true);
    }

    private List<string> ResolveDecals(N14FloraSpawnerComponent comp)
    {
        var decals = new HashSet<string>(StringComparer.Ordinal);

        foreach (var id in comp.Decals)
        {
            if (_proto.HasIndex<DecalPrototype>(id))
                decals.Add(id);
        }

        if (comp.IncludeDroughtDecals)
        {
            var excluded = new HashSet<int>(comp.DroughtExclude);
            for (var i = 1; i <= 32; i++)
            {
                if (excluded.Contains(i))
                    continue;

                var id = $"Drought{i}";
                if (_proto.HasIndex<DecalPrototype>(id))
                    decals.Add(id);
            }
        }

        if (comp.IncludeAllFloraDecals)
        {
            foreach (var proto in _proto.EnumeratePrototypes<DecalPrototype>())
            {
                if (proto.ID.StartsWith("Flora", StringComparison.Ordinal))
                    decals.Add(proto.ID);
            }
        }

        return decals.ToList();
    }

    private List<string> FilterExistingDecals(List<string> decals)
    {
        var result = new List<string>(decals.Count);
        foreach (var id in decals)
        {
            if (_proto.HasIndex<DecalPrototype>(id))
                result.Add(id);
        }

        return result;
    }

    private List<EntProtoId> FilterExisting(List<EntProtoId> prototypes, EntityUid uid)
    {
        var result = new List<EntProtoId>(prototypes.Count);
        foreach (var proto in prototypes)
        {
            if (!_proto.HasIndex(proto))
            {
                Log.Warning($"N14 flora generator {ToPrettyString(uid)} skipped missing prototype '{proto}'.");
                continue;
            }

            result.Add(proto);
        }

        return result;
    }

    private Vector2 RandomOffset(float radius, float minRadius)
    {
        var angle = _random.NextFloat() * MathF.Tau;
        var distance = _random.NextFloat(minRadius, radius);
        return new Vector2(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance);
    }
}
