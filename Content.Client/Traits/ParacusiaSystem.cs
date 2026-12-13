using System.Numerics;
using Content.Shared.Traits.Assorted.Systems;
using Robust.Shared.Random;
using Robust.Client.Player;
using Robust.Shared.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;
using Content.Shared.Traits.Assorted.Components;
using Content.Shared.Stealth.Components;

namespace Content.Client.Traits;

public sealed class ParacusiaSystem : SharedParacusiaSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    // Forge-Change: keep the active hallucination stream on the system instead of
    // the networked component. If the mob is deleted before the detach event is
    // delivered, the component (and the reference stored on it) is gone, which
    // used to orphan the client-side audio entity and leave it playing forever.
    private EntityUid? _stream;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ParacusiaComponent, ComponentStartup>(OnComponentStartup);
        SubscribeLocalEvent<ParacusiaComponent, LocalPlayerDetachedEvent>(OnPlayerDetach);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        if (_player.LocalEntity is not EntityUid localPlayer)
        {
            _stream = StopStream(_stream);
            return;
        }

        PlayParacusiaSounds(localPlayer);
    }

    private void OnComponentStartup(EntityUid uid, ParacusiaComponent component, ComponentStartup args)
    {
        component.NextIncidentTime = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(component.MinTimeBetweenIncidents, component.MaxTimeBetweenIncidents));
    }

    private void OnPlayerDetach(EntityUid uid, ParacusiaComponent component, LocalPlayerDetachedEvent args)
    {
        _stream = StopStream(_stream);
    }

    private void PlayParacusiaSounds(EntityUid uid)
    {
        if (!TryComp<ParacusiaComponent>(uid, out var paracusia))
        {
            _stream = StopStream(_stream);
            return;
        }

        // While cloaked (e.g. by a stealth boy) the Shadow must not hear whispers.
        if (TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled)
        {
            _stream = StopStream(_stream);
            paracusia.NextIncidentTime = _timing.CurTime +
                TimeSpan.FromSeconds(paracusia.MaxTimeBetweenIncidents);
            return;
        }

        if (_timing.CurTime <= paracusia.NextIncidentTime)
            return;

        // Set the new time.
        var timeInterval = _random.NextFloat(paracusia.MinTimeBetweenIncidents, paracusia.MaxTimeBetweenIncidents);
        paracusia.NextIncidentTime += TimeSpan.FromSeconds(timeInterval);

        // Offset position where the sound is played
        var randomOffset =
            new Vector2
            (
                _random.NextFloat(-paracusia.MaxSoundDistance, paracusia.MaxSoundDistance),
                _random.NextFloat(-paracusia.MaxSoundDistance, paracusia.MaxSoundDistance)
            );

        var newCoords = Transform(uid).Coordinates.Offset(randomOffset);

        // Stop the previous hallucination before starting a new one, otherwise
        // overlapping streams would be left running with no reference kept.
        _stream = StopStream(_stream);

        var sound = _audio.PlayStatic(paracusia.Sounds, uid, newCoords);
        if (sound == null)
            return;

        // Play the sound
        _stream = sound.Value.Entity;
    }

    /// <summary>
    /// Forge-Change: directly deletes a client-side audio entity instead of going
    /// through <see cref="SharedAudioSystem.Stop"/>, which silently does nothing
    /// when called outside the first predicted tick and would orphan the stream.
    /// </summary>
    private EntityUid? StopStream(EntityUid? stream)
    {
        if (stream is { } entity && !TerminatingOrDeleted(entity))
            QueueDel(entity);

        return null;
    }
}
