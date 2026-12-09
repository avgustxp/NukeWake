using Robust.Shared.Random;

namespace Content.Server._Nuclear14.Effects;

public sealed class N14SpawnOnStartupSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<N14SpawnOnStartupComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<N14SpawnOnStartupComponent> ent, ref ComponentStartup args)
    {
        var coords = _transform.GetMoverCoordinates(ent);

        foreach (var proto in ent.Comp.GuaranteedPrototypes)
        {
            Spawn(proto, coords);
        }

        if (ent.Comp.Prototypes.Count == 0)
            return;

        var count = _random.Next(ent.Comp.MinCount, ent.Comp.MaxCount + 1);
        for (var i = 0; i < count; i++)
        {
            Spawn(_random.Pick(ent.Comp.Prototypes), coords);
        }
    }
}
