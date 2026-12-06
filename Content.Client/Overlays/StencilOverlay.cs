using System.Numerics;
using Content.Client.Parallax;
using Content.Client.Viewport;
using Content.Client.Weather;
using Content.Shared._CMU14.ZLevels;
using Content.Shared._NC.Clouds; // NC - Clouds
using Content.Shared.Salvage;
using Content.Shared.Weather;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Overlays;

/// <summary>
/// Simple re-useable overlay with stencilled texture.
/// </summary>
public sealed partial class StencilOverlay : Overlay
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IEntityManager _entManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly IPrototypeManager _protoManager = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    private readonly ParallaxSystem _parallax;
    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;
    private readonly WeatherSystem _weather;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    private IRenderTexture? _blep;

    private readonly ShaderInstance _shader;
    /// Forge-Change-Start
    private readonly ShaderInstance _weatherDrawShader;

    // Stencil mask throttle: while the view is static the roofed-tile
    // stencil mask only needs rebuilding at 4 Hz to catch tile/roof changes, instead
    // of every frame. Any view change rebuilds it, since the mask is screen space.
    private TimeSpan _nextStencilUpdate;
    private Matrix3x2 _lastStencilMatrix;
    private MapId? _lastStencilMap;
    /// Forge-Change-End

    public StencilOverlay(ParallaxSystem parallax, SharedTransformSystem transform, SpriteSystem sprite, WeatherSystem weather)
    {
        ZIndex = ParallaxSystem.ParallaxZIndex + 1;
        _parallax = parallax;
        _transform = transform;
        _sprite = sprite;
        _weather = weather;
        IoCManager.InjectDependencies(this);
        _shader = _protoManager.Index<ShaderPrototype>("WorldGradientCircle").InstanceUnique();
        /// Forge-Change
        _weatherDrawShader = _protoManager.Index<ShaderPrototype>("WeatherDraw").InstanceUnique();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var mapUid = _mapManager.GetMapEntityId(args.MapId);
        var invMatrix = args.Viewport.GetWorldToLocalMatrix();

        if (_blep?.Texture.Size != args.Viewport.Size)
        {
            _blep?.Dispose();
            _blep = _clyde.CreateRenderTarget(args.Viewport.Size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "overlay-stencil"); // #Forge-Change
            _lastStencilMap = null; // #Forge-Change: новый буфер — маску нужно перестроить.
        }

        var drawWeather = args.Viewport.Eye is not ScalingViewport.ZEye { Depth: < 0 } ||
                          _config.GetCVar(CMUZLevelsCVars.WeatherLowerLayers);

        if (drawWeather && TryGetWeatherComponentForPass(args, mapUid, out var weatherMapUid, out var comp))
        {
            var maskPrepared = false; // #Forge-Change: one mask preparation for all weather effects.
            foreach (var (proto, weather) in comp.Weather)
            {
                if (!_protoManager.TryIndex<WeatherPrototype>(proto, out var weatherProto))
                    continue;
                if (weatherProto.Sprite == null)
                    continue;
                // #Forge-Change-Start: prepare once per viewport draw, rather than once per effect.
                if (!maskPrepared)
                {
                    UpdateWeatherMask(args, invMatrix);
                    maskPrepared = true;
                }
                // #Forge-Change-End
                var alpha = _weather.GetPercent(weather, weatherMapUid);
                DrawWeather(args, weatherProto, alpha); // #Forge-Change
            }
        }

        // NC - Clouds
        if (_entManager.TryGetComponent<NCCloudLayerComponent>(mapUid, out var cloudLayer))
        {
            DrawCloudLayer(args, cloudLayer, invMatrix);
            /// Forge-Change-Start
            // Other overlays share this render target and can overwrite the weather mask.
            _lastStencilMap = null;
            /// Forge-Change-End
        }
        // NC - Clouds

        if (_entManager.TryGetComponent<RestrictedRangeComponent>(mapUid, out var restrictedRangeComponent))
        {
            DrawRestrictedRange(args, restrictedRangeComponent, invMatrix);
            /// Forge-Change
            _lastStencilMap = null;
        }

        args.WorldHandle.UseShader(null);
        args.WorldHandle.SetTransform(Matrix3x2.Identity);
    }

    private bool TryGetWeatherComponentForPass(
        in OverlayDrawArgs args,
        EntityUid mapUid,
        out EntityUid weatherMapUid,
        out WeatherComponent comp)
    {
        if (_entManager.TryGetComponent<WeatherComponent>(mapUid, out var mapWeather) &&
            mapWeather.Weather.Count > 0)
        {
            weatherMapUid = mapUid;
            comp = mapWeather;
            return true;
        }

        if (args.Viewport.Eye is not ScalingViewport.ZEye zEye ||
            zEye.WeatherSourceMapId == MapId.Nullspace ||
            zEye.WeatherSourceMapId == args.MapId)
        {
            weatherMapUid = default;
            comp = default!;
            return false;
        }

        weatherMapUid = _mapManager.GetMapEntityId(zEye.WeatherSourceMapId);
        if (weatherMapUid == EntityUid.Invalid ||
            !_entManager.TryGetComponent<WeatherComponent>(weatherMapUid, out var sourceWeather) ||
            sourceWeather.Weather.Count == 0)
        {
            weatherMapUid = default;
            comp = default!;
            return false;
        }

        comp = sourceWeather;
        return true;
    }

    // #Forge-Change-Start: release the cached weather mask and other owned rendering resources.
    protected override void DisposeBehavior()
    {
        _blep?.Dispose();
        _weatherMask?.Dispose();
        _shader.Dispose();
        base.DisposeBehavior();
    }
    // #Forge-Change-End
}
