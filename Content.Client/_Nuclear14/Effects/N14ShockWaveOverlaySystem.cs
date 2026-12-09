using Content.Shared._Nuclear14.Effects;
using Robust.Client.Graphics;

namespace Content.Client._Nuclear14.Effects;

public sealed class N14ShockWaveOverlaySystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    private N14ShockWaveOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new N14ShockWaveOverlay();
        _overlayMan.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayMan.RemoveOverlay(_overlay);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<N14ShockWaveComponent>();
        while (query.MoveNext(out _, out var wave))
        {
            wave.Age += frameTime;
        }
    }
}
