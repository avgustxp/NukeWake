using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Server._N14.Structures;

/// <summary>
/// Rotates the entity on map init. This is needed because spawning an entity at
/// map coordinates overwrites the <c>Transform.rot</c> value set in the
/// prototype, while some map structures need a rotated fixture with an upright
/// (<c>noRot</c>) sprite.
/// </summary>
[RegisterComponent]
public sealed partial class N14FixedRotationComponent : Component
{
    /// <summary>
    /// Local rotation applied to the entity on map init, in degrees.
    /// </summary>
    [DataField]
    public Angle Rotation;
}
