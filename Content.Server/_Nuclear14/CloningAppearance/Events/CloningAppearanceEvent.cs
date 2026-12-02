using Content.Server.CloningAppearance.Components;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.CloningAppearance.Events;

public sealed class CloningAppearanceEvent : EntityEventArgs
{
    public ICommonSession Player { get; set; } = default!;
    public CloningAppearanceComponent Component { get; set; } = default!;
    public EntityUid? StationUid { get; set; }
    public EntityCoordinates Coords { get; set; }
}
