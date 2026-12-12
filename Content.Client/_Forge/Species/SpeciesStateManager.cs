using System;
using Content.Shared._Forge.Species;
using Robust.Client;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.Client._Forge.Species;

/// <summary>
///     Client-side cache of species unlocks and free population slots, fed by
///     <see cref="MsgSpeciesState"/>.
///     This is an IoC manager rather than an entity system so the net message is registered
///     exactly once for the lifetime of the client, instead of every time a server connection
///     starts (which would throw a duplicate-key exception).
/// </summary>
public sealed class SpeciesStateManager
{
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly IBaseClient _client = default!;

    private SpeciesState _state = new();

    public event Action? Updated;

    public void Initialize()
    {
        _net.RegisterNetMessage<MsgSpeciesState>(OnStateReceived);
        _client.RunLevelChanged += OnRunLevelChanged;
    }

    public void Shutdown()
    {
        _client.RunLevelChanged -= OnRunLevelChanged;
    }

    private void OnRunLevelChanged(object? sender, RunLevelChangedEventArgs e)
    {
        // Only clear when a new connection starts. Do NOT refresh the UI on shutdown:
        // the lobby controls may already be disposing, and touching them mid-teardown
        // can delete preview entities while the entity manager is flushing.
        if (e.NewLevel != ClientRunLevel.Connecting)
            return;

        _state = new SpeciesState();
        Updated?.Invoke();
    }

    private void OnStateReceived(MsgSpeciesState message)
    {
        _state = message.State ?? new SpeciesState();
        Updated?.Invoke();
    }

    public bool IsUnlocked(string species)
    {
        return _state.Unlocked.Contains(species);
    }

    /// <summary>
    ///     Returns the number of free slots, or null if the species has no configured limit.
    /// </summary>
    public int? GetRemainingSlots(string species)
    {
        return _state.RemainingSlots.TryGetValue(species, out var slots) ? slots : null;
    }
}
