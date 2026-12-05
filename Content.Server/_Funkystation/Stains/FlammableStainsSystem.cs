using Content.Shared.Chemistry.Components;

namespace Content.Server._Funkystation.Stains;

// Minimal stub: NukeWake does not currently port Funkystation reagent-fire stain flammability.
public sealed partial class FlammableStainsSystem : EntitySystem
{
    public void OnStainSolutionChanged(EntityUid item, Solution stain) { }
}
