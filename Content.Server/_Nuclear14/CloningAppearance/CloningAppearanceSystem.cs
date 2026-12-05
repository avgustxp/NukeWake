using Content.Server.CloningAppearance.Components;
using Content.Server.CloningAppearance.Events;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Station.Systems;
using Content.Server.Traits;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Traits;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Server.CloningAppearance;

public sealed class CloningAppearanceSystem : EntitySystem
{
    [Dependency] private readonly ISerializationManager _serialization = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly StationSpawningSystem _spawning = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly MindSystem _mindSystem = default!;
    [Dependency] private readonly EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly TraitSystem _traits = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CloningAppearanceComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<CloningAppearanceEvent>(OnPlayerSpawn);
    }

    private void OnPlayerSpawn(CloningAppearanceEvent ev)
    {
        var profile = _ticker.GetPlayerProfile(ev.Player);
        if (profile == null) return;

        var mobUid = _spawning.SpawnPlayerMob(ev.Coords, null, profile, ev.StationUid);
        
        foreach (var traitId in profile.TraitPreferences)
        {
            if (_prototypeManager.TryIndex<TraitPrototype>(traitId, out var traitPrototype))
            {
                _traits.AddTrait(mobUid, traitPrototype);
            }
        }

        var targetMind = _mindSystem.GetOrCreateMind(ev.Player.UserId);

        foreach (var entry in ev.Component.Components.Values)
        {
            var comp = (Component) _serialization.CreateCopy(entry.Component, notNullableOverride: true);
            EntityManager.AddComponent(mobUid, comp, true);
        }

        if (ev.Component.Gear != null && _prototypeManager.TryIndex(ev.Component.Gear, out var gearPrototype))
        {
            _spawning.EquipStartingGear(mobUid, gearPrototype);
        }

        foreach (var nearbyEntity in _entityLookupSystem.GetEntitiesInRange(mobUid, 1f))
        {
            if (!TryComp<CryostorageComponent>(nearbyEntity, out var cryostorageComponent))
                continue;
            if (!_container.TryGetContainer(nearbyEntity, cryostorageComponent.ContainerId, out var container))
                continue;
            if (!_container.CanInsert(mobUid, container, true))
                continue;
            _container.Insert(mobUid, container);
            break;
        }

        _mindSystem.TransferTo(targetMind, mobUid);
    }

    private void OnPlayerAttached(Entity<CloningAppearanceComponent> ent, ref PlayerAttachedEvent args)
    {
        if (TerminatingOrDeleted(ent))
            return;
            
        QueueLocalEvent(new CloningAppearanceEvent
        {
            Player = args.Player,
            Component = ent.Comp,
            StationUid = _stations.GetOwningStation(ent),
            Coords = Transform(ent).Coordinates
        });
        Del(ent);
    }
}
