using System.Globalization;
using System.Text;

namespace Dishpatch.Shared.Logging;

/// <summary>
/// The text of another company's service, for the log field "externalMessage" and for nothing else. It cannot be trusted:
/// it may carry instructions to whoever reads the log, and an AI reads it. This does not make it true or harmless. It only makes
/// sure that it stays short and on one line, and that nothing in it is invisible.
/// </summary>
public static class ExternalText
{
    public const int MaxLength = 200;

    /// <returns>Null when nothing readable is left.</returns>
    public static string? Clean(string? text)
    {
        var clean = new StringBuilder(MaxLength);
        var gap = false;
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || IsHidden(rune))
            {
                gap = clean.Length > 0;
                continue;
            }

            if (clean.Length + (gap ? 1 : 0) + rune.Utf16SequenceLength > MaxLength)
            {
                break;
            }

            clean.Append(gap ? " " : "").Append(rune);
            gap = false;
        }

        return clean.Length > 0 ? clean.ToString() : null;
    }

    /// <summary>Control characters, and those that turn the direction of the text or cannot be seen at all.</summary>
    private static bool IsHidden(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;
}
