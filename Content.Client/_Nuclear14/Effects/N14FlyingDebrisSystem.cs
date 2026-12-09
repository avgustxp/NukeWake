using Content.Shared._Nuclear14.Effects;
using Robust.Client.GameObjects;

namespace Content.Client._Nuclear14.Effects;

public sealed class N14FlyingDebrisSystem : EntitySystem
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<N14FlyingDebrisComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite))
        {
            if (!comp.Initialized)
            {
                comp.StartAlpha = sprite.Color.A;
                comp.Initialized = true;
            }

            comp.Age += frameTime;
            var fadeStart = MathF.Max(0f, comp.Lifetime - comp.FadeDuration);
            if (comp.Age >= fadeStart && comp.FadeDuration > 0f)
            {
                var t = MathF.Min(1f, (comp.Age - fadeStart) / comp.FadeDuration);
                var color = sprite.Color;
                _sprite.SetColor((uid, sprite), color.WithAlpha(comp.StartAlpha * (1f - t)));
            }
        }
    }
}
