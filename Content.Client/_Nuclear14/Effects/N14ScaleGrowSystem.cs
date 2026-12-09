using System.Numerics;
using Content.Shared._Nuclear14.Effects;
using Robust.Client.GameObjects;

namespace Content.Client._Nuclear14.Effects;

public sealed class N14ScaleGrowSystem : EntitySystem
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<N14ScaleGrowComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite))
        {
            if (!comp.Initialized)
            {
                comp.Initialized = true;
                _sprite.SetScale((uid, sprite), new Vector2(comp.StartScale, comp.StartScale));
            }

            comp.Age += frameTime;
            var t = comp.Duration <= 0f ? 1f : MathF.Min(1f, comp.Age / comp.Duration);
            // Ease out a bit
            var eased = 1f - MathF.Pow(1f - t, 2f);
            var scale = comp.StartScale + (comp.EndScale - comp.StartScale) * eased;
            _sprite.SetScale((uid, sprite), new Vector2(scale, scale));
        }
    }
}
