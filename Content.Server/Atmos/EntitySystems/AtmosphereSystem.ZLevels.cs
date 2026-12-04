using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>
    ///     Makes a freshly created z-level inherit the ambient atmosphere of another map.
    /// </summary>
    /// <remarks>
    ///     If the source map has a <see cref="MapAtmosphereComponent"/> it is copied as-is. Otherwise the source is
    ///     a station-like map surrounded by vacuum, so the new level is given standard breathable air instead. This
    ///     keeps a new empty upper z-level from suffocating players who walk on it.
    /// </remarks>
    public void InheritAtmosphere(EntityUid sourceMap, EntityUid targetMap)
    {
        // A map only gets its MapAtmosphere applied to grids that also have a GridAtmosphere. Adding one up front
        // means tiles placed later on the new level are immediately filled with the inherited air. Grids can
        // either live on the map entity itself or be a child of it.
        EnsureComp<GridAtmosphereComponent>(ResolveAtmosphereGrid(targetMap));

        if (TryComp<MapAtmosphereComponent>(sourceMap, out var sourceMapAtmos))
        {
            SetMapAtmosphere(targetMap, sourceMapAtmos.Space, sourceMapAtmos.Mixture);
            return;
        }

        var air = new GasMixture(Atmospherics.CellVolume)
        {
            Temperature = Atmospherics.T20C,
        };
        air.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
        air.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);

        SetMapAtmosphere(targetMap, space: false, air);
    }

    private EntityUid ResolveAtmosphereGrid(EntityUid mapUid)
    {
        if (HasComp<MapGridComponent>(mapUid))
            return mapUid;

        if (TryComp<TransformComponent>(mapUid, out var mapXform))
        {
            var children = mapXform.ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                if (HasComp<MapGridComponent>(child))
                    return child;
            }
        }

        return mapUid;
    }
}
