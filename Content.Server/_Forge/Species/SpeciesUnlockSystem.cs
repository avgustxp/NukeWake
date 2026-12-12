using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Content.Server.Chat.Managers;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Interaction.Events;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Server.Player;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Forge.Species;

/// <summary>
///     Persists per-account species unlocks and stealth-boy progress.
///     The data lives in a small JSON file in the server user-data folder so it survives
///     round restarts without requiring a database migration.
/// </summary>
public sealed class SpeciesUnlockSystem : EntitySystem
{
    /// <summary>
    ///     How long a player has to spend cloaked as a Supermutant to unlock the Shadow species.
    /// </summary>
    public static readonly TimeSpan ShadowStealthRequirement = TimeSpan.FromMinutes(4);

    private static readonly ResPath StorePath = new("/species_unlocks.json");

    [Dependency] private readonly IResourceManager _res = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private readonly Dictionary<string, PlayerSpeciesUnlockData> _data = new();
    private bool _dirty;
    private float _saveTimer;

    public override void Initialize()
    {
        base.Initialize();

        Load();
        SubscribeLocalEvent<N14SpeciesUnlockComponent, UseInHandEvent>(OnUnlockItemUsed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_dirty)
            return;

        _saveTimer += frameTime;
        if (_saveTimer < 10f)
            return;

        _saveTimer = 0f;
        Save();
    }

    public override void Shutdown()
    {
        base.Shutdown();

        if (_dirty)
            Save();
    }

    public bool IsUnlocked(NetUserId user, string species)
    {
        return _data.TryGetValue(user.UserId.ToString(), out var data) && data.Unlocked.Contains(species);
    }

    public HashSet<string> GetUnlocked(NetUserId user)
    {
        if (!_data.TryGetValue(user.UserId.ToString(), out var data))
            return new HashSet<string>();

        return new HashSet<string>(data.Unlocked);
    }

    public void Unlock(NetUserId user, string species)
    {
        var key = user.UserId.ToString();
        if (!_data.TryGetValue(key, out var data))
        {
            data = new PlayerSpeciesUnlockData();
            _data[key] = data;
        }

        if (data.Unlocked.Contains(species))
            return;

        data.Unlocked.Add(species);
        _dirty = true;

        if (_players.TryGetSessionById(user, out var session))
        {
            var name = _prototypes.TryIndex<SpeciesPrototype>(species, out var prototype)
                ? Loc.GetString(prototype.Name)
                : species;

            _chat.DispatchServerMessage(session,
                Loc.GetString("species-unlock-chat", ("species", name)));
        }
    }

    /// <summary>
    ///     Adds cloaked time for a Supermutant and unlocks Shadow once the total requirement is met.
    /// </summary>
    public void AddStealthTime(NetUserId user, float seconds)
    {
        if (seconds <= 0f || IsUnlocked(user, "Shadow"))
            return;

        var key = user.UserId.ToString();
        if (!_data.TryGetValue(key, out var data))
        {
            data = new PlayerSpeciesUnlockData();
            _data[key] = data;
        }

        data.StealthSeconds += seconds;
        _dirty = true;

        if (data.StealthSeconds < ShadowStealthRequirement.TotalSeconds)
            return;

        data.StealthSeconds = ShadowStealthRequirement.TotalSeconds;
        Unlock(user, "Shadow");
    }

    private void OnUnlockItemUsed(Entity<N14SpeciesUnlockComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        if (!TryComp<ActorComponent>(args.User, out var actor) || actor.PlayerSession == null)
            return;

        var user = actor.PlayerSession;
        if (IsUnlocked(user.UserId, ent.Comp.Species))
        {
            _chat.DispatchServerMessage(user, Loc.GetString("species-unlock-already"));
            return;
        }

        Unlock(user.UserId, ent.Comp.Species);
        QueueDel(ent.Owner);
        args.Handled = true;
    }

    private void Load()
    {
        try
        {
            if (!_res.UserData.Exists(StorePath))
                return;

            using var stream = _res.UserData.OpenRead(StorePath);
            using var reader = new StreamReader(stream);
            var raw = reader.ReadToEnd();

            var loaded = JsonSerializer.Deserialize<Dictionary<string, PlayerSpeciesUnlockData>>(raw);
            if (loaded == null)
                return;

            _data.Clear();
            foreach (var (key, value) in loaded)
            {
                if (value != null)
                    _data[key] = value;
            }
        }
        catch (Exception e)
        {
            Log.Error($"Failed to load species unlock data: {e}");
        }
    }

    private void Save()
    {
        try
        {
            using var stream = _res.UserData.OpenWrite(StorePath);
            using var writer = new StreamWriter(stream);
            writer.Write(JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
            _dirty = false;
        }
        catch (Exception e)
        {
            Log.Error($"Failed to save species unlock data: {e}");
        }
    }

    public sealed class PlayerSpeciesUnlockData
    {
        public List<string> Unlocked { get; set; } = new();
        public double StealthSeconds { get; set; }
    }
}
