using System.Numerics;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Nuclear14.Spawners;

public sealed class N14RuinGeneratorSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly ITileDefinitionManager _tileDef = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<N14RuinGeneratorComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<N14RuinGeneratorComponent> ent, ref ComponentStartup args)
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
            Log.Error($"Failed to generate N14 ruin for {ToPrettyString(ent)}: {e}");
        }

        if (ent.Comp.DeleteAfterSpawn && !TerminatingOrDeleted(ent) && Exists(ent))
            QueueDel(ent);
    }

    private void Generate(Entity<N14RuinGeneratorComponent> ent)
    {
        var comp = ent.Comp;
        var walls = FilterN14(comp.WallPrototypes, ent);
        var debris = FilterN14(comp.DebrisPrototypes, ent);

        if (walls.Count == 0 && debris.Count == 0)
        {
            Log.Warning($"N14 ruin generator {ToPrettyString(ent)} has no valid N14 prototypes to spawn.");
            return;
        }

        var width = Math.Max(2, _random.Next(comp.MinWidth, comp.MaxWidth + 1));
        var height = Math.Max(2, _random.Next(comp.MinHeight, comp.MaxHeight + 1));

        var origin = Transform(ent).Coordinates;
        var startX = -(width / 2);
        var startY = -(height / 2);

        PlaceFloorTiles(ent, origin, startX, startY, width, height);

        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                var perimeter = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                var coords = origin.Offset(new Vector2(startX + x, startY + y));

                if (perimeter)
                {
                    if (_random.Prob(comp.GapChance))
                    {
                        if (debris.Count > 0 && _random.Prob(comp.GapDebrisChance))
                            TrySpawn(_random.Pick(debris), coords, ent, randomizeDirection: true);
                        continue;
                    }

                    if (walls.Count > 0 && _random.Prob(comp.WallChance))
                        TrySpawn(_random.Pick(walls), coords, ent, randomizeDirection: false);

                    continue;
                }

                if (debris.Count > 0 && _random.Prob(comp.DebrisChance))
                    TrySpawn(_random.Pick(debris), coords, ent, randomizeDirection: true);
            }
        }
    }

    private List<EntProtoId> FilterN14(List<EntProtoId> prototypes, EntityUid uid)
    {
        var result = new List<EntProtoId>(prototypes.Count);
        foreach (var proto in prototypes)
        {
            var id = (string) proto;
            if (!_proto.HasIndex(proto))
            {
                Log.Warning($"N14 ruin generator {ToPrettyString(uid)} skipped missing prototype '{id}'.");
                continue;
            }

            result.Add(proto);
        }

        return result;
    }

    private void PlaceFloorTiles(Entity<N14RuinGeneratorComponent> ent, EntityCoordinates origin, int startX, int startY, int width, int height)
    {
        if (ent.Comp.FloorTiles.Count == 0)
            return;

        var gridUid = origin.GetGridUid(EntityManager);
        if (gridUid == null || !TryComp<MapGridComponent>(gridUid.Value, out var grid))
            return;

        var tileIds = new List<ushort>();
        foreach (var tileName in ent.Comp.FloorTiles)
        {
            if (_tileDef.TryGetDefinition(tileName, out var def))
                tileIds.Add(def.TileId);
            else
                Log.Warning($"N14 ruin generator {ToPrettyString(ent)} skipped missing tile '{tileName}'.");
        }

        if (tileIds.Count == 0)
            return;

        var originTile = _map.TileIndicesFor(gridUid.Value, grid, origin);
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                if (!_random.Prob(0.75f))
                    continue;

                var indices = new Vector2i(originTile.X + startX + x, originTile.Y + startY + y);
                var tile = new Tile(_random.Pick(tileIds));
                _map.SetTile(gridUid.Value, grid, indices, tile);
            }
        }
    }

    private void TrySpawn(EntProtoId proto, EntityCoordinates coords, EntityUid uid, bool randomizeDirection = false)
    {
        try
        {
            var spawned = EntityManager.SpawnEntity(proto, coords);
            if (randomizeDirection)
            {
                var rot = _random.Next(0, 4) * 90f;
                _transform.SetLocalRotation(spawned, Angle.FromDegrees(rot));
            }
        }
        catch (EntityCreationException e)
        {
            Log.Warning($"N14 ruin generator {ToPrettyString(uid)} failed to spawn '{proto}': {e}");
        }
    }
}
