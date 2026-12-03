using Content.Server.Light.Components;
using Content.Server.Light.EntitySystems;
using Content.Shared._NC14.DayNightCycle;
using Content.Shared._Starlight.CCVar;
using Content.Shared._Starlight.Light.NightLighting;
using Content.Shared.Light.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Server._Starlight.Light.NightShift;

/// <summary>
/// Dims powered lights during the night shift. Reads DayNightCycle time read-only.
/// </summary>
public sealed class NightShiftSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly PoweredLightSystem _poweredLight = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(5);
    private TimeSpan _nextUpdate;

    private bool _enabled;
    private float _startHour;
    private float _endHour;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, StarlightCCVars.NightShiftEnabled, v => _enabled = v, true);
        Subs.CVar(_cfg, StarlightCCVars.NightShiftStartHour, v => _startHour = v, true);
        Subs.CVar(_cfg, StarlightCCVars.NightShiftEndHour, v => _endHour = v, true);

        SubscribeLocalEvent<PoweredLightComponent, ComponentStartup>(OnLightStartup);
    }

    private void OnLightStartup(EntityUid uid, PoweredLightComponent light, ComponentStartup args)
    {
        UpdateLightDim(uid, light);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;

        var query = EntityQueryEnumerator<PoweredLightComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var light, out _))
        {
            UpdateLightDim(uid, light);
        }
    }

    private void UpdateLightDim(EntityUid uid, PoweredLightComponent light)
    {
        var xform = Transform(uid);
        if (xform.MapUid is not { } mapUid)
            return;

        var shouldDim = _enabled && IsNight(mapUid);
        var dimmed = HasComp<NightLightingDimmedComponent>(uid);

        if (shouldDim == dimmed)
            return;

        if (shouldDim)
        {
            var comp = EnsureComp<NightLightingDimmedComponent>(uid);
            comp.EnergyMultiplier = 0.5f;
            comp.RadiusMultiplier = 0.85f;
            comp.PowerMultiplier = 0.5f;
            comp.Tint = Color.FromHex("#FFDDCC");
            Dirty(uid, comp);
        }
        else
        {
            RemComp<NightLightingDimmedComponent>(uid);
        }

        _poweredLight.UpdateLight(uid, light);
    }

    private bool IsNight(EntityUid mapUid)
    {
        if (!TryComp<DayNightCycleComponent>(mapUid, out var cycle))
            return false;

        // DayNightCycleComponent.CurrentCycleTime is normalized 0..1 over the cycle.
        // Convert configured hours (0..24) to normalized.
        var t = cycle.CurrentCycleTime % 1f;
        if (t < 0f) t += 1f;

        var start = (_startHour / 24f) % 1f;
        var end = (_endHour / 24f) % 1f;

        if (start > end)
            return t >= start || t < end;

        return t >= start && t < end;
    }
}
