using Content.Server.Atmos.Components;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>
    ///     Makes a freshly created z-level inherit the ambient atmosphere of another map.
    /// </summary>
    /// <remarks>
    ///     This clones the map's <see cref="MapAtmosphereComponent"/> (if any) and copies the gas mixture of
    ///     every non-space grid tile. Without this, a new upper z-level would start as vacuum and players would
    ///     suffocate even though the level below is breathable.
    /// </remarks>
    public void InheritAtmosphere(EntityUid sourceMap, EntityUid targetMap)
    {
        if (TryComp<MapAtmosphereComponent>(sourceMap, out var sourceMapAtmos))
        {
            var targetMapAtmos = EnsureComp<MapAtmosphereComponent>(targetMap);
            targetMapAtmos.Mixture = sourceMapAtmos.Mixture.Clone();
            targetMapAtmos.Space = sourceMapAtmos.Space;
        }

        // Ensure the new grid gets an atmosphere even if the source grid never had one assigned.
        var targetAtmos = EnsureComp<GridAtmosphereComponent>(targetMap);

        if (!TryComp<GridAtmosphereComponent>(sourceMap, out var sourceAtmos))
            return;

        foreach (var (indices, sourceTile) in sourceAtmos.Tiles)
        {
            // Space tiles are governed by the map atmosphere, which was already cloned above.
            if (sourceTile.Air == null || sourceTile.MapAtmosphere || sourceTile.NoGridTile)
                continue;

            var targetTile = GetOrNewTile(targetMap, targetAtmos, indices, invalidateNew: false);
            targetTile.Air = sourceTile.Air.Clone();
            targetTile.Space = sourceTile.Space;
        }
    }
}
