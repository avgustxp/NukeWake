using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._Forge.ShadowMadness;

/// <summary>
/// Marks a mob as affected by the Shadow race madness and stores tuning values
/// for the client-side hallucinations. Hallucinations are generated locally by
/// each client, so they are only ever seen by the player that owns the mob.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ShadowMadnessComponent : Component
{
    [DataField]
    public float MinVoiceInterval = 30f;

    [DataField]
    public float MaxVoiceInterval = 70f;

    [DataField]
    public SoundSpecifier VoiceSounds = new SoundCollectionSpecifier("ShadowMadnessVoice");

    /// <summary>
    /// Ambient whisper loop/sound played while madness is active (resource under /Audio/_Forge/ShadowMadness).
    /// </summary>
    [DataField]
    public SoundSpecifier WhisperSound = new SoundPathSpecifier("/Audio/_Forge/ShadowMadness/whisper.ogg");

    [DataField]
    public List<string> VoiceMessages = new()
    {
        "shadow-madness-voice-1",
        "shadow-madness-voice-2",
        "shadow-madness-voice-3",
        "shadow-madness-voice-4",
        "shadow-madness-voice-5",
        "shadow-madness-voice-6",
    };

    [DataField]
    public float MinItemInterval = 8f;

    [DataField]
    public float MaxItemInterval = 20f;

    [DataField]
    public float ItemChance = 0.55f;

    /// <summary>
    /// Optional whitelist of item prototypes. When empty, a random N14 item
    /// prototype is picked from all available items.
    /// </summary>
    [DataField]
    public List<string> PhantomItems = new();

    [DataField]
    public float MinPhantomMobInterval = 18f;

    [DataField]
    public float MaxPhantomMobInterval = 40f;

    [DataField]
    public float PhantomMobChance = 0.6f;

    [DataField]
    public List<string> PhantomMobs = new()
    {
        "ShadowPhantomDeathclaw",
        "ShadowPhantomYaoGuai",
        "ShadowPhantomRadscorpion",
    };

    [DataField]
    public float PhantomMobSpeed = 3.5f;

    [DataField]
    public float MinDoppelgangerInterval = 30f;

    [DataField]
    public float MaxDoppelgangerInterval = 70f;

    [DataField]
    public float DoppelgangerChance = 0.5f;

    [DataField]
    public List<string> Doppelgangers = new()
    {
        "ShadowPhantomRaider",
        "ShadowPhantomPsycho",
    };

    [DataField]
    public float DoppelgangerDuration = 5f;

    [DataField]
    public float PickupRange = 1.1f;

    [DataField]
    public float FadeDuration = 0.8f;

    [DataField]
    public float PhantomItemLifetime = 45f;

    /// <summary>
    /// After reaching this fraction of "felt" damage (0..1), only visual fake damage is shown,
    /// phantoms stop attacking visuals and fade out.
    /// </summary>
    [DataField]
    public float FakeDamageThreshold = 0.7f;

    /// <summary>
    /// Interval (seconds) for phantom mobs to apply a visual fake hit to the player.
    /// </summary>
    [DataField]
    public float PhantomHitInterval = 3.5f;
}
