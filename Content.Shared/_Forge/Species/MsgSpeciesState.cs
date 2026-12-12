using System.Collections.Generic;
using System.IO;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Forge.Species;

/// <summary>
///     Per-player species state used by the character editor: which species this player has
///     unlocked and how many free population slots each limited species currently has.
/// </summary>
[Serializable, NetSerializable]
public sealed class SpeciesState
{
    public HashSet<string> Unlocked = new();
    public Dictionary<string, int> RemainingSlots = new();
}

/// <summary>
///     Sent by the server to a player to keep the character editor in sync with species
///     unlocks and population limits. Remaining slots are computed excluding the receiver,
///     so a player who already holds a slot can still select jobs for that species.
/// </summary>
public sealed class MsgSpeciesState : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public SpeciesState State = default!;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        var length = buffer.ReadVariableInt32();

        using var stream = new MemoryStream();
        buffer.ReadAlignedMemory(stream, length);
        serializer.DeserializeDirect(stream, out State);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        using var stream = new MemoryStream();
        serializer.SerializeDirect(stream, State);
        buffer.WriteVariableInt32((int) stream.Length);
        stream.TryGetBuffer(out var segment);
        buffer.Write(segment);
    }
}
