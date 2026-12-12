using System.Linq;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Shared._Forge.Species;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Robust.Server.Player;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Forge.Species;

/// <summary>
///     Enforces per-species population limits configured on <see cref="SpeciesPrototype"/>.
///     Round-start limits are applied to the whole ready pool before spawning, while late joins
///     are checked against the players that are already in the round.
///     Also keeps clients informed about free slots so the lobby can warn before spawning.
/// </summary>
public sealed class SpeciesLimitSystem : EntitySystem
{
    private const float StateBroadcastInterval = 2f;

    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SpeciesUnlockSystem _unlocks = default!;

    private float _broadcastTimer;

    public override void Initialize()
    {
        base.Initialize();

        _net.RegisterNetMessage<MsgSpeciesState>();

        SubscribeLocalEvent<RulePlayerSpawningEvent>(OnRulePlayerSpawning);
        SubscribeLocalEvent<PlayerBeforeSpawnEvent>(OnPlayerBeforeSpawn);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _broadcastTimer += frameTime;
        if (_broadcastTimer < StateBroadcastInterval)
            return;

        _broadcastTimer = 0f;
        BroadcastState();
    }

    private void OnRulePlayerSpawning(RulePlayerSpawningEvent ev)
    {
        if (ev.Profiles.Count == 0)
            return;

        // Locked species must fall back before population caps are assigned.
        foreach (var session in ev.PlayerPool)
        {
            if (ev.Profiles.TryGetValue(session.UserId, out var profile) &&
                !IsSpeciesAvailableTo(session.UserId, profile.Species))
            {
                ApplyFallback(profile, session, locked: true);
            }
        }

        var counts = CountProfiles(ev.Profiles.Values);
        var total = ev.Profiles.Count;

        // Calculate every cap up front so that reassigning one species does not change another.
        var caps = new Dictionary<string, int>();
        foreach (var species in _prototypes.EnumeratePrototypes<SpeciesPrototype>())
        {
            if (TryGetCap(species, counts, total, out var cap))
                caps[species.ID] = cap;
        }

        if (caps.Count == 0)
            return;

        foreach (var (speciesId, cap) in caps)
        {
            var kept = 0;

            // PlayerPool order is stable, so the same players keep their species between attempts.
            foreach (var session in ev.PlayerPool)
            {
                if (!ev.Profiles.TryGetValue(session.UserId, out var profile) ||
                    profile.Species != speciesId)
                {
                    continue;
                }

                if (kept < cap)
                {
                    kept++;
                    continue;
                }

                ApplyFallback(profile, session);
            }
        }
    }

    private void OnPlayerBeforeSpawn(PlayerBeforeSpawnEvent ev)
    {
        // Round-start spawning is handled as a whole in OnRulePlayerSpawning.
        if (!ev.LateJoin)
            return;

        if (!_prototypes.TryIndex<SpeciesPrototype>(ev.Profile.Species, out var species))
            return;

        if (!IsSpeciesAvailableTo(ev.Player.UserId, species.ID))
        {
            ApplyFallback(ev.Profile, ev.Player, locked: true);
            return;
        }

        var counts = CountLivePlayers();
        var total = counts.Values.Sum();

        if (!TryGetCap(species, counts, total, out var cap))
            return;

        if (counts.GetValueOrDefault(species.ID) < cap)
            return;

        ApplyFallback(ev.Profile, ev.Player);
    }

    private bool IsSpeciesAvailableTo(NetUserId user, string speciesId)
    {
        if (!_prototypes.TryIndex<SpeciesPrototype>(speciesId, out var species))
            return true;

        return !species.RequiresUnlock || _unlocks.IsUnlocked(user, speciesId);
    }

    private void BroadcastState()
    {
        foreach (var session in _players.Sessions)
        {
            var counts = CountSelectedProfiles();
            var total = counts.Values.Sum();

            string? ownSpecies = null;
            if (_preferences.TryGetCachedPreferences(session.UserId, out var prefs) &&
                prefs.SelectedCharacter is HumanoidCharacterProfile profile)
            {
                ownSpecies = profile.Species;
            }

            var state = new SpeciesState
            {
                Unlocked = _unlocks.GetUnlocked(session.UserId),
            };

            foreach (var species in _prototypes.EnumeratePrototypes<SpeciesPrototype>())
            {
                if (!TryGetCap(species, counts, total, out var cap))
                    continue;

                var usedByOthers = counts.GetValueOrDefault(species.ID);
                if (ownSpecies == species.ID)
                    usedByOthers = Math.Max(0, usedByOthers - 1);

                state.RemainingSlots[species.ID] = Math.Max(0, cap - usedByOthers);
            }

            var msg = new MsgSpeciesState { State = state };
            _net.ServerSendMessage(msg, session.Channel);
        }
    }

    private Dictionary<string, int> CountSelectedProfiles()
    {
        var counts = new Dictionary<string, int>();

        foreach (var session in _players.Sessions)
        {
            if (!_preferences.TryGetCachedPreferences(session.UserId, out var prefs))
                continue;

            if (prefs.SelectedCharacter is not HumanoidCharacterProfile profile)
                continue;

            counts[profile.Species] = counts.GetValueOrDefault(profile.Species) + 1;
        }

        return counts;
    }

    private static Dictionary<string, int> CountProfiles(IEnumerable<HumanoidCharacterProfile> profiles)
    {
        var counts = new Dictionary<string, int>();

        foreach (var profile in profiles)
            counts[profile.Species] = counts.GetValueOrDefault(profile.Species) + 1;

        return counts;
    }

    private Dictionary<string, int> CountLivePlayers()
    {
        var counts = new Dictionary<string, int>();
        var query = EntityQueryEnumerator<ActorComponent, HumanoidAppearanceComponent>();

        while (query.MoveNext(out _, out _, out var appearance))
        {
            var species = appearance.Species.Id;
            counts[species] = counts.GetValueOrDefault(species) + 1;
        }

        return counts;
    }

    private bool TryGetCap(
        SpeciesPrototype species,
        IReadOnlyDictionary<string, int> counts,
        int total,
        out int cap)
    {
        int? limit = species.MaxPlayers;

        if (species.PlayersPerSlot is { } playersPerSlot && playersPerSlot > 0)
        {
            var otherPlayers = total;

            foreach (var other in _prototypes.EnumeratePrototypes<SpeciesPrototype>())
            {
                if (other.ExcludeFromPopulationCount)
                    otherPlayers -= counts.GetValueOrDefault(other.ID);
            }

            var dynamicLimit = Math.Max(0, otherPlayers) / playersPerSlot;
            limit = limit is null ? dynamicLimit : Math.Min(limit.Value, dynamicLimit);
        }

        if (limit is null)
        {
            cap = 0;
            return false;
        }

        cap = Math.Max(0, limit.Value);
        return true;
    }

    private void ApplyFallback(HumanoidCharacterProfile profile, ICommonSession session, bool locked = false)
    {
        var fallback = SharedHumanoidAppearanceSystem.DefaultSpecies;

        profile.Species = fallback;
        profile.Appearance = HumanoidCharacterAppearance.DefaultWithSpecies(fallback);

        _chat.DispatchServerMessage(session,
            Loc.GetString(locked ? "species-locked-fallback" : "species-limit-fallback"));
    }
}
