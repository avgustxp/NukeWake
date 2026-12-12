using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Forge.Loot;

/// <summary>
///     Handles <see cref="N14RandomStorageSpawnComponent"/> by rolling each entry and inserting
///     the spawned entity into the container's storage.
/// </summary>
public sealed class N14RandomStorageSpawnSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<N14RandomStorageSpawnComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<N14RandomStorageSpawnComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Entries.Count == 0 || !TryComp<StorageComponent>(ent, out var storage))
            return;

        var coordinates = _transform.GetMoverCoordinates(ent.Owner);

        foreach (var entry in ent.Comp.Entries)
        {
            if (!_random.Prob(entry.Probability))
                continue;

            var spawned = Spawn(entry.Prototype, coordinates);
            if (!_storage.Insert(ent.Owner, spawned, out _, storageComp: storage, playSound: false))
                QueueDel(spawned);
        }
    }
}
