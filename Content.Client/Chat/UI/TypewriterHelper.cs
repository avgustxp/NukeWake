using System.Text;
using Robust.Shared.Utility;

namespace Content.Client.Chat.UI;

/// <summary>
/// Shared helpers for revealing text one character at a time.
/// </summary>
public static class TypewriterHelper
{
    /// <summary>
    /// How many characters per second a typewriter reveal shows by default.
    /// </summary>
    public const float CharsPerSecond = 20f;

    /// <summary>
    /// Long messages speed up so they do not take longer than this to reveal.
    /// </summary>
    public const float MaxDuration = 4f;

    /// <summary>
    /// Limits how often the text is rebuilt, so frequent or long messages do not spam layout updates.
    /// </summary>
    public const float UpdateInterval = 1f / 30f;

    public static int CountRunes(FormattedMessage message)
    {
        var count = 0;
        foreach (var node in message.Nodes)
        {
            if (node.Name != null)
                continue;

            var text = node.Value.StringValue;
            if (string.IsNullOrEmpty(text))
                continue;

            foreach (var _ in text.EnumerateRunes())
                count++;
        }

        return count;
    }

    /// <summary>
    /// Builds a copy of the message that shows only the first <paramref name="visibleRunes"/> characters.
    /// Markup tags are kept intact, so colors and other formatting animate along with the text.
    /// </summary>
    public static FormattedMessage Truncate(FormattedMessage source, int visibleRunes)
    {
        var result = new FormattedMessage(source.Count);
        var remaining = visibleRunes;

        foreach (var node in source.Nodes)
        {
            if (node.Name == null)
            {
                var text = node.Value.StringValue;
                if (string.IsNullOrEmpty(text) || remaining <= 0)
                    continue;

                var builder = new StringBuilder(Math.Min(text.Length, remaining));
                foreach (var rune in text.EnumerateRunes())
                {
                    if (remaining <= 0)
                        break;

                    builder.Append(rune.ToString());
                    remaining--;
                }

                if (builder.Length > 0)
                    result.AddText(builder.ToString());

                continue;
            }

            var single = new FormattedMessage(1);
            single.PushTag(node);
            result.AddMessage(single);
        }

        return result;
    }
}