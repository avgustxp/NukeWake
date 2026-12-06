using System.Numerics;

namespace Content.Server._CMU14.ZLevels.Weather;

/// <summary>
/// Marks a generated weather-blocking marker. Such a marker is placed on a z-level below every non-empty tile
/// of the level above it, so weather cannot pass through the floor above.
/// </summary>
[RegisterComponent]
public sealed partial class CMUZLevelWeatherBlockerComponent : Component
{
    /// <summary>
    /// The z-level network this marker belongs to. Runtime-only: saved markers get rebuilt when their network
    /// is next updated.
    /// </summary>
    public EntityUid NetworkUid = EntityUid.Invalid;

    /// <summary>
    /// The map whose tile is covered by this marker.
    /// </summary>
    public EntityUid SourceMap;

    /// <summary>
    /// Tile indices on the source map this marker was generated for.
    /// </summary>
    public Vector2i Tile;
}
