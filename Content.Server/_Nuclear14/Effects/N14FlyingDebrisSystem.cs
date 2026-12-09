using System.Numerics;
using Content.Shared._Nuclear14.Effects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;

namespace Content.Server._Nuclear14.Effects;

public sealed class N14FlyingDebrisSystem : EntitySystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<N14FlyingDebrisComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<N14FlyingDebrisComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Initialized)
            return;

        ent.Comp.Initialized = true;

        var physics = EnsureComp<PhysicsComponent>(ent);
        _physics.SetBodyType(ent, BodyType.Dynamic, body: physics);
        _physics.WakeBody(ent, body: physics);
        _physics.SetLinearDamping(ent, physics, 0.5f);
        _physics.SetAngularDamping(ent, physics, 0.2f);

        var angle = _random.NextFloat(0f, MathF.Tau);
        var speed = _random.NextFloat(ent.Comp.MinSpeed, ent.Comp.MaxSpeed);
        _physics.SetLinearVelocity(ent, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed, body: physics);
        _physics.SetAngularVelocity(ent, _random.NextFloat(ent.Comp.MinAngularVelocity, ent.Comp.MaxAngularVelocity), body: physics);
    }
}
