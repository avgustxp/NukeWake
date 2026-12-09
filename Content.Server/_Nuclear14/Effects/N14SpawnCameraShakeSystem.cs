using System.Numerics;
using Content.Server.Camera;
using Content.Shared.Camera;
using Robust.Shared.Player;

namespace Content.Server._Nuclear14.Effects;

public sealed class N14SpawnCameraShakeSystem : EntitySystem
{
    [Dependency] private readonly CameraRecoilSystem _camera = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<N14SpawnCameraShakeComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<N14SpawnCameraShakeComponent> ent, ref ComponentStartup args)
    {
        var origin = _transform.GetMapCoordinates(ent);
        if (origin.MapId == Robust.Shared.Map.MapId.Nullspace)
            return;

        var query = EntityQueryEnumerator<ActorComponent, CameraRecoilComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var recoil, out var xform))
        {
            var targetPos = _transform.GetMapCoordinates(xform);
            if (targetPos.MapId != origin.MapId)
                continue;

            var delta = targetPos.Position - origin.Position;
            var distance = delta.Length();
            if (distance > ent.Comp.Range)
                continue;

            if (distance <= 0.001f)
                delta = Vector2.UnitX;
            else
                delta /= distance;

            var falloff = 1f - distance / ent.Comp.Range;
            var kick = -delta * ent.Comp.Strength * falloff;
            _camera.KickCamera(uid, kick);
        }
    }
}
