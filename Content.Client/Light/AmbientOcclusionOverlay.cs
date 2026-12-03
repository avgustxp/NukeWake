using System.Numerics;
using Content.Client.Graphics;
using Content.Shared._Starlight.CCVar;
using Content.Shared.Physics;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client.Light;

/// <summary>
/// Applies a cheap ambient-occlusion-like darkening around occluders (walls) to the viewport.
/// NukeWake-compatible adaptation of Starlight's AO overlay: uses the older entity lookup API.
/// </summary>
public sealed partial class AmbientOcclusionOverlay : Overlay
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfgManager = default!;
    [Dependency] private IEntityManager _entManager = default!;

    private readonly EntityLookupSystem _lookup;
    private readonly SharedTransformSystem _xform;

    private readonly OverlayResourceCache<CachedResources> _resources = new();
    private readonly List<EntityUid> _occluders = new();

    private Color _color = StarlightCCVars.DefaultAmbientOcclusionColor;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public AmbientOcclusionOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = AfterLightTargetOverlay.ContentZIndex + 1;

        _lookup = _entManager.System<EntityLookupSystem>();
        _xform = _entManager.System<SharedTransformSystem>();

        _cfgManager.OnValueChanged(StarlightCCVars.AmbientOcclusionColor, OnColorChanged, true);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var viewport = args.Viewport;
        var worldHandle = args.WorldHandle;
        var mapId = args.MapId;
        var worldBounds = args.WorldBounds;
        var eye = viewport.Eye;
        if (eye == null)
            return;
        var target = viewport.RenderTarget;
        var resolutionScale = Math.Clamp(_cfgManager.GetCVar(StarlightCCVars.AmbientOcclusionResolutionScale), 0.1f, 1f);
        var aoSize = new Vector2i(
            Math.Max(1, (int) MathF.Ceiling(target.Size.X * resolutionScale)),
            Math.Max(1, (int) MathF.Ceiling(target.Size.Y * resolutionScale)));
        var lightScale = aoSize / (Vector2) viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);
        var distance = _cfgManager.GetCVar(StarlightCCVars.AmbientOcclusionDistance);
        var expandedBounds = worldBounds.Enlarged(distance / EyeManager.PixelsPerMeter);

        var res = _resources.GetForViewport(viewport, static _ => new CachedResources());

        if (res.AOTarget?.Texture.Size != aoSize)
        {
            res.AOTarget?.Dispose();
            res.AOTarget = _clyde.CreateRenderTarget(aoSize,
                new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                name: "ambient-occlusion-target");
        }

        if (res.AOBlurBuffer?.Texture.Size != aoSize)
        {
            res.AOBlurBuffer?.Dispose();
            res.AOBlurBuffer = _clyde.CreateRenderTarget(aoSize,
                new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                name: "ambient-occlusion-blur-target");
        }

        var aoTarget = res.AOTarget!;
        var worldToTarget = aoTarget.GetWorldToLocalMatrix(eye, scale);
        var expansion = distance / EyeManager.PixelsPerMeter;

        worldHandle.RenderInRenderTarget(aoTarget,
            () =>
            {
                worldHandle.UseShader(null);
                worldHandle.SetTransform(Matrix3x2.Identity);

                foreach (var uid in _lookup.GetEntitiesIntersecting(mapId, expandedBounds))
                {
                    if (!_entManager.TryGetComponent(uid, out OccluderComponent? occluder) || !occluder.Enabled)
                        continue;

                    var bounds = occluder.BoundingBox;
                    var matrix = Matrix3x2.Multiply(_xform.GetWorldMatrix(uid), worldToTarget);
                    var min = Vector2.Transform(bounds.BottomLeft, matrix);
                    var max = Vector2.Transform(bounds.TopRight, matrix);
                    worldHandle.DrawRect(new Box2(min, max), Color.White);
                }
            },
            Color.Transparent);

        _clyde.BlurRenderTarget(viewport, aoTarget, res.AOBlurBuffer, eye, 7f);

        worldHandle.SetTransform(Matrix3x2.Identity);
        worldHandle.UseShader(null);
        worldHandle.DrawTextureRect(aoTarget.Texture, worldBounds, _color);
    }

    private void OnColorChanged(string value)
    {
        _color = Color.FromHex(value);
    }

    protected override void DisposeBehavior()
    {
        _cfgManager.UnsubValueChanged(StarlightCCVars.AmbientOcclusionColor, OnColorChanged);
        _resources.Dispose();
        base.DisposeBehavior();
    }

    private sealed class CachedResources : IDisposable
    {
        public IRenderTexture? AOTarget;
        public IRenderTexture? AOBlurBuffer;

        public void Dispose()
        {
            AOTarget?.Dispose();
            AOBlurBuffer?.Dispose();
        }
    }
}
