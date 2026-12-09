using System.Numerics;
using Content.Shared.Explosion;
using Content.Shared._Nuclear14.Effects;
using Content.Shared.Explosion.Components;
using Robust.Server.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Server.Explosion.EntitySystems;

// This part of the system handled send visual / overlay data to clients.
public sealed partial class ExplosionSystem : EntitySystem
{
    public void InitVisuals()
    {
        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentGetState>(OnGetState);
    }

    private void OnGetState(EntityUid uid, ExplosionVisualsComponent component, ref ComponentGetState args)
    {
        Dictionary<NetEntity, Dictionary<int, List<Vector2i>>> tileLists = new();
        foreach (var (grid, data) in component.Tiles)
        {
            tileLists.Add(GetNetEntity(grid), data);
        }

        args.State = new ExplosionVisualsState(
            component.Epicenter,
            component.ExplosionType,
            component.Intensity,
            component.SpaceTiles,
            tileLists,
            component.SpaceMatrix,
            component.SpaceTileSize);
    }

    /// <summary>
    ///     Constructor for the shared <see cref="ExplosionEvent"/> using the server-exclusive explosion classes.
    /// </summary>
    private EntityUid CreateExplosionVisualEntity(MapCoordinates epicenter, string prototype, Matrix3x2 spaceMatrix, ExplosionSpaceTileFlood? spaceData, IEnumerable<ExplosionGridTileFlood> gridData, List<float> iterationIntensity)
    {
        // TEST: spawn custom N14 explosion effect (damage is handled by explosion system separately).
        var totalTiles = 0;
        if (spaceData != null)
        {
            foreach (var list in spaceData.TileLists.Values)
            {
                if (list != null)
                    totalTiles += list.Count;
            }
        }

        foreach (var grid in gridData)
        {
            foreach (var list in grid.TileLists.Values)
            {
                if (list != null)
                    totalTiles += list.Count;
            }
        }

        var scale = Math.Clamp(MathF.Sqrt(Math.Max(1, totalTiles)) / 6f, 0.6f, 5f);
        var effect = Spawn("N14EffectExplosionShockwave", epicenter);

        if (TryComp<N14ScaleGrowComponent>(effect, out var grow))
        {
            grow.StartScale = 0.25f * scale;
            grow.EndScale = 1.0f * scale;
            Dirty(effect, grow);
        }

        if (TryComp<N14ShockWaveComponent>(effect, out var wave))
        {
            wave.EndRadius = 7f * scale;
            wave.Width = 0.9f * scale;
            wave.PeakAmplitude = 18f * scale;
            Dirty(effect, wave);
        }

        // Keep a dummy entity for explosion lifetime tracking, but skip vanilla explosion visuals.
        var explosionEntity = Spawn(null, MapCoordinates.Nullspace);
        return explosionEntity;
    }
}
