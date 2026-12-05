using System;
using System.Buffers;
using System.Globalization;
using System.Text;

namespace ArchitectureKit;

// Quotes a text for a message, such as 'go.cqrs'. A message may end up in a log, and the text may
// come from outside, such as an ID in a request, so everything that is not printable is written as
// an escape sequence, as Go does with %q: a line break cannot start a line of its own, and a
// character that looks like another one, such as a non-breaking space, can be told apart from it.
internal static class Quoted
{
    public static string Of(string text)
    {
        var builder = new StringBuilder(text.Length + 2);
        builder.Append('\'');

        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            // A lone surrogate is no character, so it cannot be decoded, and is written as the
            // code unit it is.
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var length) != OperationStatus.Done)
            {
                builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)remaining[0]:x4}");
                remaining = remaining[1..];
                continue;
            }

            AppendRune(builder, rune);
            remaining = remaining[length..];
        }

        return builder.Append('\'').ToString();
    }

    private static void AppendRune(StringBuilder builder, Rune rune)
    {
        switch (rune.Value)
        {
            case '\\':
                builder.Append(@"\\");
                return;
            case '\'':
                builder.Append(@"\'");
                return;
            case '\n':
                builder.Append(@"\n");
                return;
            case '\r':
                builder.Append(@"\r");
                return;
            case '\t':
                builder.Append(@"\t");
                return;
        }

        if (IsPrintable(rune))
        {
            builder.Append(rune.ToString());
        }
        else if (rune.IsBmp)
        {
            builder.Append(CultureInfo.InvariantCulture, $"\\u{rune.Value:x4}");
        }
        else
        {
            builder.Append(CultureInfo.InvariantCulture, $"\\U{rune.Value:x8}");
        }
    }

    // Printable are letters, marks, numbers, punctuation, symbols, and the ASCII space, as Go
    // defines it, which leaves out control and format characters, line and paragraph separators,
    // other spaces, and code points that are private or not assigned.
    private static bool IsPrintable(Rune rune) =>
        rune.Value == ' ' || Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter => true,
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark => true,
            UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber => true,
            UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation => true,
            UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
                or UnicodeCategory.OtherSymbol => true,
            _ => false,
        };
}
