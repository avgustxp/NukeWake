using System.Numerics;
using Content.Shared._Nuclear14.Effects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Nuclear14.Effects;

public sealed class N14ShockWaveOverlay : Overlay
{
    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    private SharedTransformSystem? _xformSystem;

    public const int MaxCount = 5;
    private const float MaxDistance = 30f;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly ShaderInstance _shader;
    private readonly Vector2[] _positions = new Vector2[MaxCount];
    private readonly float[] _radii = new float[MaxCount];
    private readonly float[] _widths = new float[MaxCount];
    private readonly float[] _amplitudes = new float[MaxCount];
    private int _count;

    public N14ShockWaveOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypeManager.Index<ShaderPrototype>("N14ShockWave").Instance().Duplicate();
        _shader.SetParameter("maxDistance", MaxDistance * EyeManager.PixelsPerMeter);
        ZIndex = 102;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye == null)
            return false;
        if (_xformSystem is null && !_entMan.TrySystem(out _xformSystem))
            return false;

        _count = 0;
        var query = _entMan.EntityQueryEnumerator<N14ShockWaveComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var wave, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var mapPos = _xformSystem.GetWorldPosition(uid);
            if ((mapPos - args.WorldAABB.ClosestPoint(mapPos)).LengthSquared() > MaxDistance * MaxDistance)
                continue;

            var tempCoords = args.Viewport.WorldToLocal(mapPos);
            tempCoords.Y = args.Viewport.Size.Y - tempCoords.Y;

            var t = wave.Duration <= 0f ? 1f : MathF.Min(1f, wave.Age / wave.Duration);
            var radius = MathHelper.Lerp(wave.StartRadius, wave.EndRadius, t);

            float amplitude;
            if (t < 0.2f)
                amplitude = MathHelper.Lerp(wave.StartAmplitude, wave.PeakAmplitude, t / 0.2f);
            else
                amplitude = MathHelper.Lerp(wave.PeakAmplitude, wave.EndAmplitude, (t - 0.2f) / 0.8f);

            _positions[_count] = tempCoords;
            _radii[_count] = radius * EyeManager.PixelsPerMeter;
            _widths[_count] = wave.Width * EyeManager.PixelsPerMeter;
            _amplitudes[_count] = amplitude;
            _count++;

            if (_count == MaxCount)
                break;
        }

        return _count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || args.Viewport.Eye == null)
            return;

        _shader.SetParameter("renderScale", args.Viewport.RenderScale * args.Viewport.Eye.Scale);
        _shader.SetParameter("count", _count);
        _shader.SetParameter("position", _positions);
        _shader.SetParameter("radius", _radii);
        _shader.SetParameter("width", _widths);
        _shader.SetParameter("amplitude", _amplitudes);
        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);

        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(_shader);
        worldHandle.DrawRect(args.WorldAABB, Color.White);
        worldHandle.UseShader(null);
    }
}
