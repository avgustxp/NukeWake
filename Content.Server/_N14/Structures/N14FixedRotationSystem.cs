using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Server._N14.Structures;

public sealed class N14FixedRotationSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<N14FixedRotationComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<N14FixedRotationComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);

        // Respect a rotation an entity already has (for example one set by a
        // mapper in the map editor), only fix up unrotated instances.
        if (!xform.LocalRotation.EqualsApprox(Angle.Zero))
            return;

        _transform.SetLocalRotation(ent, ent.Comp.Rotation, xform);
    }
}
