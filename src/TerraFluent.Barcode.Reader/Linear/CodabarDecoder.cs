using System.Text;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>Codabar (NW-7, ANSI/AIM BC3), framed by start and stop characters A, B, C or D.</summary>
internal sealed class CodabarDecoder : ILinearDecoder
{
    private const string Alphabet = "0123456789-$:/.+ABCD";

    // 7-element patterns (bar, space, bar, ...), first element in the most significant bit; 1 = wide.
    private static readonly int[] Patterns =
    {
        0x003, 0x006, 0x009, 0x060, 0x012, 0x042, 0x021, 0x024, 0x030, 0x048,
        0x00C, 0x018, 0x045, 0x051, 0x054, 0x015,
        0x01A, 0x029, 0x00B, 0x00E,
    };

    private const int FirstGuard = 16;

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        for (var i = from | 1; i + 8 + 8 < count; i += 2)
        {
            var index = Classify(runs, i, out var narrow);
            if (index < FirstGuard) continue;
            if (runs[i - 1] < narrow * 5) continue; // quiet zone (10 narrow modules nominal)
            var match = DecodeFrom(runs, count, i, narrow, options);
            if (match is not null) return match;
        }

        return null;
    }

    private static int Classify(int[] runs, int offset, out double narrow)
    {
        var pattern = Runs.WideNarrow(runs, offset, 7, out narrow, out _);
        return pattern < 0 ? -1 : Array.IndexOf(Patterns, pattern);
    }

    private static LinearMatch? DecodeFrom(int[] runs, int count, int first, double narrow, BarcodeReaderOptions options)
    {
        var chars = new StringBuilder();
        chars.Append(Alphabet[Classify(runs, first, out _)]);
        var pos = first + 7;
        while (true)
        {
            if (pos + 8 >= count) return null;
            if (runs[pos] > narrow * 4) return null; // inter-character gap
            pos++;
            var index = Classify(runs, pos, out _);
            if (index < 0) return null;
            chars.Append(Alphabet[index]);
            pos += 7;
            if (index >= FirstGuard)
            {
                if (runs[pos] < narrow * 5) return null;
                break;
            }

            if (chars.Length > 80) return null;
        }

        if (chars.Length < 3) return null;
        var text = chars.ToString();
        if (!options.CodabarStartStop) text = text.Substring(1, text.Length - 2);
        return new LinearMatch(BarcodeType.Codabar, text, "]F0", first, pos);
    }
}
