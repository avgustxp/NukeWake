using Content.Shared._Starlight.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Client.Light.EntitySystems;

public sealed class PlanetLightSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GetClearColorEvent>(OnClearColor);

        _overlayMan.AddOverlay(new BeforeLightTargetOverlay());
        _overlayMan.AddOverlay(new RoofOverlay(EntityManager));
        _overlayMan.AddOverlay(new TileEmissionOverlay(EntityManager));
        _overlayMan.AddOverlay(new LightBlurOverlay());
        _overlayMan.AddOverlay(new AfterLightTargetOverlay());

        _cfg.OnValueChanged(StarlightCCVars.AmbientOcclusion, OnAmbientOcclusionChanged, true);
    }

    private void OnAmbientOcclusionChanged(bool enabled)
    {
        if (enabled)
            _overlayMan.AddOverlay(new AmbientOcclusionOverlay());
        else
            _overlayMan.RemoveOverlay<AmbientOcclusionOverlay>();
    }

    private void OnClearColor(ref GetClearColorEvent ev)
    {
        ev.Color = Color.Transparent;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _cfg.UnsubValueChanged(StarlightCCVars.AmbientOcclusion, OnAmbientOcclusionChanged);
        _overlayMan.RemoveOverlay<BeforeLightTargetOverlay>();
        _overlayMan.RemoveOverlay<RoofOverlay>();
        _overlayMan.RemoveOverlay<TileEmissionOverlay>();
        _overlayMan.RemoveOverlay<LightBlurOverlay>();
        _overlayMan.RemoveOverlay<AfterLightTargetOverlay>();
        _overlayMan.RemoveOverlay<AmbientOcclusionOverlay>();
    }
}
