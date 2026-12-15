using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._Forge.ShadowMadness;
using Content.Shared.Chat;
using Content.Shared.Ghost;
using Content.Shared.Item;
using Content.Shared.Mind.Components;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using ShadowDrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Forge.ShadowMadness;

/// <summary>
/// Generates client-side-only hallucinations for the local player if their mob
/// has <see cref="ShadowMadnessComponent"/>. Because everything is created
/// locally, no other player (including another Shadow) can see or hear it.
/// </summary>
public sealed class ShadowMadnessSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly ILocalizationManager _loc = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private enum PhantomKind
    {
        Item,
        Mob,
        Doppelganger,
    }

    private sealed class Phantom
    {
        public EntityUid Entity;
        public PhantomKind Kind;
        public float ExpiresAt;
        public float FadeStart = -1f;
        public EntityUid? Target;
        public float Speed;
    }

    private readonly List<Phantom> _phantoms = new();

    private EntityUid? _localPlayer;
    private EntityUid? _voiceStream;
    private EntityUid? _whisperStream;
    private ShadowMadnessComponent? _madness;
    private bool _suppressed;

    private float _nextVoice;
    private float _nextItem;
    private float _nextMob;
    private float _nextDoppelganger;

    private float _fakeDamageAccum;
    private float _nextPhantomHit;
    private bool _fakeDamagePhase;
    private const float FakeHpAssumed = 100f;

    private float Now => (float) _timing.CurTime.TotalSeconds;

    public override void Initialize()
    {
        base.Initialize();

        // Forge-Change: make sure the looping whisper is torn down the moment
        // the local player is detached from the Shadow mob (death, respawn or
        // role change). Relying only on the per-frame Update check could leave
        // the client-side audio entity alive forever if the old mob is deleted
        // before the next Update, or if Stop() is a no-op outside the first
        // predicted tick.
        SubscribeLocalEvent<ShadowMadnessComponent, LocalPlayerDetachedEvent>(OnLocalPlayerDetached);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var local = _player.LocalEntity;
        if (local != _localPlayer)
        {
            Reset();
            _localPlayer = local;
        }

        if (_localPlayer is not { Valid: true } player)
            return;

        if (!TryComp<ShadowMadnessComponent>(player, out var madness))
        {
            if (_phantoms.Count > 0)
                ClearPhantoms();

            _voiceStream = StopStream(_voiceStream);
            _whisperStream = StopStream(_whisperStream);
            _madness = null;
            _suppressed = false;
            return;
        }

        if (_madness != madness)
        {
            _madness = madness;
            _suppressed = false;
            Schedule(madness);
            _fakeDamageAccum = 0f;
            _fakeDamagePhase = false;
            _nextPhantomHit = Now + madness.PhantomHitInterval;
            _whisperStream = StopStream(_whisperStream);
        }

        // While the Shadow is cloaked, all madness manifestations disappear: phantoms,
        // voices, the looping whisper and fake damage feedback are suppressed.
        var cloaked = TryComp<StealthComponent>(player, out var stealth) && stealth.Enabled;
        if (cloaked)
        {
            if (!_suppressed)
            {
                _suppressed = true;
                ClearPhantoms();
                _voiceStream = StopStream(_voiceStream);
                _whisperStream = StopStream(_whisperStream);
                _fakeDamageAccum = 0f;
                _fakeDamagePhase = false;
            }

            return;
        }

        if (_suppressed)
        {
            _suppressed = false;
            Schedule(madness);
            _nextPhantomHit = Now + madness.PhantomHitInterval;
            _fakeDamageAccum = 0f;
            _fakeDamagePhase = false;
        }

        if (madness.WhisperSound != null && _whisperStream == null)
        {
            _whisperStream = _audio.PlayGlobal(madness.WhisperSound, player,
                AudioParams.Default.WithLoop(true).WithVolume(0f))?.Entity;
        }

        Tick(frameTime, player, madness);
    }

    private void Schedule(ShadowMadnessComponent madness)
    {
        var now = Now;
        _nextVoice = now + Rand(madness.MinVoiceInterval, madness.MaxVoiceInterval);
        _nextItem = now + Rand(madness.MinItemInterval, madness.MaxItemInterval);
        _nextMob = now + Rand(madness.MinPhantomMobInterval, madness.MaxPhantomMobInterval);
        _nextDoppelganger = now + Rand(madness.MinDoppelgangerInterval, madness.MaxDoppelgangerInterval);
    }

    private void Tick(float frameTime, EntityUid player, ShadowMadnessComponent madness)
    {
        var now = Now;

        if (now >= _nextVoice)
        {
            _nextVoice = now + Rand(madness.MinVoiceInterval, madness.MaxVoiceInterval);
            PlayVoice(player, madness);
        }

        if (now >= _nextItem)
        {
            _nextItem = now + Rand(madness.MinItemInterval, madness.MaxItemInterval);
            if (_random.Prob(madness.ItemChance))
                SpawnPhantomItem(now, player, madness);
        }

        if (!_fakeDamagePhase && now >= _nextMob)
        {
            _nextMob = now + Rand(madness.MinPhantomMobInterval, madness.MaxPhantomMobInterval);
            if (_random.Prob(madness.PhantomMobChance))
                SpawnPhantomMob(now, player, madness);
        }

        if (!_fakeDamagePhase && now >= _nextDoppelganger)
        {
            _nextDoppelganger = now + Rand(madness.MinDoppelgangerInterval, madness.MaxDoppelgangerInterval);
            if (_random.Prob(madness.DoppelgangerChance))
                SpawnDoppelganger(now, player, madness);
        }

        UpdatePhantoms(frameTime, now, player, madness);
    }

    private void PlayVoice(EntityUid player, ShadowMadnessComponent madness)
    {
        _voiceStream = _audio.PlayLocal(madness.VoiceSounds, player, player,
            AudioParams.Default.WithVolume(-2f))?.Entity;

        if (madness.VoiceMessages.Count == 0)
            return;

        var key = _random.Pick(madness.VoiceMessages);
        var text = _loc.GetString(key);
        var wrapped = $"[color=#b48ead]{_loc.GetString("shadow-madness-voice-chat", ("message", text))}[/color]";

        var chat = _ui.GetUIController<ChatUIController>();
        var message = new ChatMessage(ChatChannel.Local, text, wrapped, NetEntity.Invalid, null,
            ignoreChatStack: true);
        chat.ProcessChatMessage(message, speechBubble: false);
    }

    private void SpawnPhantomItem(float now, EntityUid player, ShadowMadnessComponent madness)
    {
        EntityPrototype? itemProto;
        SpriteComponent? itemSprite;

        if (madness.PhantomItems.Count > 0)
        {
            var proto = _random.Pick(madness.PhantomItems);
            if (!_prototype.TryIndex(proto, out itemProto) ||
                !itemProto.TryGetComponent(out itemSprite))
                return;
        }
        else
        {
            itemProto = PickRandomItem(out itemSprite);
            if (itemProto == null || itemSprite == null)
                return;
        }

        var coords = _transform.GetMoverCoordinates(player);
        // Spawn off-screen (beyond typical view) so it appears from outside the screen
        var offset = RandomOffset(12f, 20f);

        // Do not spawn the real item prototype locally: it can contain
        // components that only exist on the server. Instead, spawn a
        // sprite-only entity and copy the item's appearance onto it.
        var uid = EntityManager.SpawnEntity("ShadowPhantomItem", coords.Offset(offset));

        if (!TryComp<SpriteComponent>(uid, out var sprite))
        {
            QueueDel(uid);
            return;
        }

        _sprite.SetBaseRsi((uid, sprite), itemSprite.BaseRSI);
        _sprite.SetScale((uid, sprite), itemSprite.Scale);

        foreach (var layer in itemSprite.AllLayers)
        {
            if (layer is not SpriteComponent.Layer spriteLayer)
                continue;

            var index = _sprite.AddLayer((uid, sprite), spriteLayer.ToPrototypeData(), null);
            _sprite.LayerSetOffset((uid, sprite), index, spriteLayer.Offset);

            if (spriteLayer.Texture != null)
                _sprite.LayerSetTexture((uid, sprite), index, spriteLayer.Texture);
        }

        _sprite.SetColor((uid, sprite), Color.White);
        _sprite.SetDrawDepth((uid, sprite), (int) ShadowDrawDepth.Items);

        _phantoms.Add(new Phantom
        {
            Entity = uid,
            Kind = PhantomKind.Item,
            ExpiresAt = now + madness.PhantomItemLifetime,
        });
    }

    /// <summary>
    /// Picks a random N14 item prototype using reservoir sampling, so no large
    /// list has to be built. Only the item's appearance is used, so prototypes
    /// containing server-only components are fine.
    /// </summary>
    private EntityPrototype? PickRandomItem(out SpriteComponent? sprite)
    {
        EntityPrototype? chosen = null;
        var count = 0;

        foreach (var proto in _prototype.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || proto.HideSpawnMenu ||
                !proto.ID.StartsWith("N14", StringComparison.Ordinal) ||
                !proto.TryGetComponent<ItemComponent>(out _) ||
                !proto.TryGetComponent<SpriteComponent>(out _))
                continue;

            count++;
            if (_random.Prob(1f / count))
                chosen = proto;
        }

        sprite = null;
        if (chosen == null)
            return null;

        chosen.TryGetComponent(out sprite);
        return chosen;
    }

    private void SpawnPhantomMob(float now, EntityUid player, ShadowMadnessComponent madness)
    {
        if (madness.PhantomMobs.Count == 0)
            return;

        var proto = _random.Pick(madness.PhantomMobs);
        if (!_prototype.HasIndex<EntityPrototype>(proto))
            return;

        var coords = _transform.GetMoverCoordinates(player);
        var offset = RandomOffset(6f, 10f);
        var uid = EntityManager.SpawnEntity(proto, coords.Offset(offset));

        if (TryComp<SpriteComponent>(uid, out var sprite))
            _sprite.SetDrawDepth((uid, sprite), (int) ShadowDrawDepth.Mobs);

        _phantoms.Add(new Phantom
        {
            Entity = uid,
            Kind = PhantomKind.Mob,
            ExpiresAt = now + 15f,
            Speed = madness.PhantomMobSpeed,
        });
    }

    private void SpawnDoppelganger(float now, EntityUid player, ShadowMadnessComponent madness)
    {
        if (madness.Doppelgangers.Count == 0)
            return;

        var targets = FindDoppelgangerTargets(player);
        if (targets.Count == 0)
            return;

        var proto = _random.Pick(madness.Doppelgangers);
        if (!_prototype.HasIndex<EntityPrototype>(proto))
            return;

        var target = _random.Pick(targets);
        var targetXform = Transform(target);

        // Spawn at the target's world position instead of its coordinates, so
        // that players inside containers still produce a sane illusion.
        var uid = EntityManager.SpawnEntity(proto,
            new MapCoordinates(_transform.GetWorldPosition(targetXform), targetXform.MapID));

        if (TryComp<SpriteComponent>(uid, out var sprite))
            _sprite.SetDrawDepth((uid, sprite), (int) ShadowDrawDepth.OverMobs);

        _phantoms.Add(new Phantom
        {
            Entity = uid,
            Kind = PhantomKind.Doppelganger,
            ExpiresAt = now + madness.DoppelgangerDuration,
            Target = target,
        });
    }

    private List<EntityUid> FindDoppelgangerTargets(EntityUid player)
    {
        var result = new List<EntityUid>();
        var playerXform = Transform(player);
        var playerPos = _transform.GetWorldPosition(playerXform);

        var query = EntityQueryEnumerator<MindContainerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var mind, out var xform))
        {
            if (uid == player || !mind.HasMind || HasComp<GhostComponent>(uid) || xform.MapID != playerXform.MapID)
                continue;

            if (HasDoppelganger(uid))
                continue;

            var distance = (_transform.GetWorldPosition(xform) - playerPos).Length();
            if (distance is < 0.5f or > 12f)
                continue;

            result.Add(uid);
        }

        return result;
    }

    private bool HasDoppelganger(EntityUid target)
    {
        foreach (var phantom in _phantoms)
        {
            if (phantom.Kind == PhantomKind.Doppelganger && phantom.Target == target)
                return true;
        }

        return false;
    }

    private void UpdatePhantoms(float frameTime, float now, EntityUid player, ShadowMadnessComponent madness)
    {
        for (var i = _phantoms.Count - 1; i >= 0; i--)
        {
            var phantom = _phantoms[i];
            if (!Exists(phantom.Entity))
            {
                _phantoms.RemoveAt(i);
                continue;
            }

            switch (phantom.Kind)
            {
                case PhantomKind.Item:
                    if (!UpdateItem(phantom, now, player, madness))
                    {
                        _phantoms.RemoveAt(i);
                    }

                    break;
                case PhantomKind.Mob:
                    if (!UpdateMob(phantom, frameTime, now, player))
                    {
                        _phantoms.RemoveAt(i);
                    }

                    break;
                case PhantomKind.Doppelganger:
                    if (!UpdateDoppelganger(phantom, now))
                    {
                        _phantoms.RemoveAt(i);
                    }

                    break;
            }
        }
    }

    private bool UpdateItem(Phantom phantom, float now, EntityUid player, ShadowMadnessComponent madness)
    {
        if (phantom.FadeStart < 0f)
        {
            var distance = (_transform.GetWorldPosition(phantom.Entity) -
                            _transform.GetWorldPosition(player)).Length();

            if (distance <= madness.PickupRange || now >= phantom.ExpiresAt)
                phantom.FadeStart = now;
        }

        if (phantom.FadeStart < 0f)
            return true;

        var alpha = 1f - (now - phantom.FadeStart) / madness.FadeDuration;
        if (alpha <= 0f)
        {
            QueueDel(phantom.Entity);
            return false;
        }

        if (TryComp<SpriteComponent>(phantom.Entity, out var sprite))
            _sprite.SetColor((phantom.Entity, sprite), Color.White.WithAlpha(alpha));

        return true;
    }

    private bool UpdateMob(Phantom phantom, float frameTime, float now, EntityUid player)
    {
        if (_fakeDamagePhase)
        {
            if (phantom.FadeStart < 0f)
                phantom.FadeStart = now;
            return FadeOutPhantom(phantom, now, _madness?.FadeDuration ?? 0.8f);
        }

        if (now >= phantom.ExpiresAt)
        {
            if (phantom.FadeStart < 0f)
                phantom.FadeStart = now;
            return FadeOutPhantom(phantom, now, _madness?.FadeDuration ?? 0.8f);
        }

        var current = _transform.GetWorldPosition(phantom.Entity);
        var target = _transform.GetWorldPosition(player);
        var delta = target - current;

        // The phantom never actually reaches the player: it vanishes right
        // before the "attack" lands (visual fake hit).
        if (delta.LengthSquared() <= 1.3f * 1.3f)
        {
            TryApplyFakeHit(now);
            if (phantom.FadeStart < 0f)
                phantom.FadeStart = now;
            return FadeOutPhantom(phantom, now, _madness?.FadeDuration ?? 0.8f);
        }

        var direction = delta.Normalized();
        _transform.SetWorldPosition(phantom.Entity, current + direction * phantom.Speed * frameTime);

        if (TryComp<SpriteComponent>(phantom.Entity, out var sprite))
        {
            sprite.EnableDirectionOverride = true;
            sprite.DirectionOverride = delta.GetDir();
        }

        return true;
    }

    private bool FadeOutPhantom(Phantom phantom, float now, float duration)
    {
        if (phantom.FadeStart < 0f)
            phantom.FadeStart = now;

        var alpha = 1f - (now - phantom.FadeStart) / MathF.Max(0.01f, duration);
        if (alpha <= 0f)
        {
            QueueDel(phantom.Entity);
            return false;
        }

        if (TryComp<SpriteComponent>(phantom.Entity, out var sprite))
            _sprite.SetColor((phantom.Entity, sprite), Color.White.WithAlpha(alpha));

        return true;
    }

    private void TryApplyFakeHit(float now)
    {
        if (_madness == null || _fakeDamagePhase)
            return;

        if (now < _nextPhantomHit)
            return;

        _nextPhantomHit = now + _madness.PhantomHitInterval;
        _fakeDamageAccum += FakeHpAssumed * 0.12f; // visual-only "damage" chunks

        // show fake damage feedback (chat hint) only before threshold
        if (_fakeDamageAccum / FakeHpAssumed < _madness.FakeDamageThreshold)
        {
            var chat = _ui.GetUIController<ChatUIController>();
            var msg = _loc.GetString("shadow-madness-fake-hit");
            var wrapped = $"[color=#ff5555]{msg}[/color]";
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.Local, msg, wrapped, NetEntity.Invalid, null, ignoreChatStack: true), speechBubble: false);
        }
        else
        {
            _fakeDamagePhase = true;
            var chat = _ui.GetUIController<ChatUIController>();
            var msg = _loc.GetString("shadow-madness-fake-end");
            var wrapped = $"[color=#b48ead]{msg}[/color]";
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.Local, msg, wrapped, NetEntity.Invalid, null, ignoreChatStack: true), speechBubble: false);
        }
    }

    private bool UpdateDoppelganger(Phantom phantom, float now)
    {
        if (now >= phantom.ExpiresAt ||
            phantom.Target is not { } target ||
            !Exists(target))
        {
            QueueDel(phantom.Entity);
            return false;
        }

        _transform.SetWorldPosition(phantom.Entity, _transform.GetWorldPosition(target));

        if (TryComp<SpriteComponent>(phantom.Entity, out var sprite))
        {
            sprite.EnableDirectionOverride = true;
            sprite.DirectionOverride = _transform.GetWorldRotation(target).GetDir();
        }

        return true;
    }

    private Vector2 RandomOffset(float minDistance, float maxDistance)
    {
        var angle = _random.NextFloat(0f, MathF.PI * 2f);
        var distance = _random.NextFloat(minDistance, maxDistance);
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;
    }

    private float Rand(float min, float max)
    {
        if (max <= min)
            return min;

        return _random.NextFloat(min, max);
    }

    private void Reset()
    {
        ClearPhantoms();
        _voiceStream = StopStream(_voiceStream);
        _whisperStream = StopStream(_whisperStream);
        _madness = null;
        _localPlayer = null;
        _suppressed = false;
        _fakeDamageAccum = 0f;
        _fakeDamagePhase = false;
    }

    private void OnLocalPlayerDetached(EntityUid uid, ShadowMadnessComponent component, LocalPlayerDetachedEvent args)
    {
        Reset();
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

    private void ClearPhantoms()
    {
        foreach (var phantom in _phantoms)
        {
            if (Exists(phantom.Entity))
                QueueDel(phantom.Entity);
        }

        _phantoms.Clear();
    }


}
