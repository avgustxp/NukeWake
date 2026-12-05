using Content.Client._Starlight.Light;
using Content.Shared._Starlight.CCVar;

// ReSharper disable CheckNamespace
namespace Content.Client.Options.UI.Tabs;

public sealed partial class GraphicsTab
{
    private void AddLightingOptions()
    {
        Control.AddOptionPercentSlider(
            StarlightCCVars.ScreenBrightness,
            ScreenBrightnessSlider,
            ScreenPostProcessOverlay.MinBrightness,
            ScreenPostProcessOverlay.MaxBrightness);

        // All sub-sliders stay visible regardless of the checkbox state.
        Control.AddOptionCheckBox(StarlightCCVars.GlobalIllumination, GlobalIlluminationCheckBox);
        Control.AddOption(new OptionSliderIntCVar(
            Control,
            _cfg,
            StarlightCCVars.GlobalIlluminationRays,
            GlobalIlluminationRaysSlider,
            4,
            32,
            (_, value) => value.ToString()));

        Control.AddOptionCheckBox(StarlightCCVars.NightVision, NightVisionCheckBox);
        Control.AddOptionCheckBox(StarlightCCVars.Vignette, VignetteCheckBox);
        Control.AddOptionCheckBox(StarlightCCVars.Bloom, BloomCheckBox);
        Control.AddOptionCheckBox(StarlightCCVars.FilmGrain, FilmGrainCheckBox);

        Control.AddOptionPercentSlider(StarlightCCVars.NightVisionStrength, NightVisionStrengthSlider);
        Control.AddOptionPercentSlider(StarlightCCVars.VignetteStrength, VignetteStrengthSlider);
        Control.AddOptionPercentSlider(StarlightCCVars.BloomStrength, BloomStrengthSlider, 0f, 3f);
        Control.AddOptionPercentSlider(StarlightCCVars.BloomThreshold, BloomThresholdSlider, 0f, 0.6f);
        Control.AddOption(new OptionSliderFloatCVar(
            Control,
            _cfg,
            StarlightCCVars.BloomRadius,
            BloomRadiusSlider,
            2f,
            30f,
            1f,
            (_, value) => value.ToString("0")));

    }
}
