using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server.Traits;

/// <summary>
///     Marker applied by legion perks that forbid the use of firearms.
/// </summary>
[RegisterComponent]
public sealed partial class TraitNoGunsComponent : Component
{
}

/// <summary>
///     Improves throwing speed for knives (and therefore makes them fly straighter).
/// </summary>
[RegisterComponent]
public sealed partial class TraitKnifeThrowComponent : Component
{
    [DataField]
    public float ThrowSpeedMultiplier = 1.5f;
}

public sealed class LegionPerkSystem : EntitySystem
{
    [Dependency] private readonly TagSystem _tags = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TraitNoGunsComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<TraitKnifeThrowComponent, BeforeThrowEvent>(OnBeforeThrow);
    }

    private void OnShotAttempted(EntityUid uid, TraitNoGunsComponent component, ref ShotAttemptedEvent args)
    {
        args.Cancel();
    }

    private void OnAttemptShoot(ref AttemptShootEvent args)
    {
        if (!HasComp<TraitNoGunsComponent>(args.User))
            return;

        args.Cancelled = true;
        args.Message = Loc.GetString("legion-perk-no-guns-popup");
    }

    private void OnBeforeThrow(EntityUid uid, TraitKnifeThrowComponent component, ref BeforeThrowEvent args)
    {
        if (!_tags.HasTag(args.ItemUid, "Knife"))
            return;

        args.ThrowSpeed *= component.ThrowSpeedMultiplier;
    }
}
