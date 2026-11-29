using System.Text;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>Interleaved 2 of 5 (ISO/IEC 16390) and ITF-14.</summary>
internal sealed class ItfDecoder : ILinearDecoder
{
    // Five-element digit patterns, first element in the most significant bit; 1 = wide.
    private static readonly int[] Patterns = { 0x06, 0x11, 0x09, 0x18, 0x05, 0x14, 0x0C, 0x03, 0x12, 0x0A };

    private const int MinDigits = 6;

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        for (var i = from | 1; i + 4 + 10 + 3 < count; i += 2)
        {
            // Start: four narrow elements (bar, space, bar, space).
            var narrow = Runs.Sum(runs, i, 4) / 4.0;
            var ok = true;
            for (var k = 0; k < 4 && ok; k++) ok = Math.Abs(runs[i + k] - narrow) <= Math.Max(1.0, narrow * 0.5);
            if (!ok) continue;
            if (runs[i - 1] < narrow * 6) continue; // quiet zone (10 narrow modules nominal)
            var match = DecodeFrom(runs, count, i, narrow, options);
            if (match is not null) return match;
        }

        return null;
    }

    private static LinearMatch? DecodeFrom(int[] runs, int count, int first, double narrow, BarcodeReaderOptions options)
    {
        var digits = new StringBuilder();
        var pos = first + 4;
        var bars = new int[5];
        var spaces = new int[5];
        while (true)
        {
            // Stop: wide bar, narrow space, narrow bar, then the quiet zone.
            if (pos + 3 < count && IsStop(runs, pos, narrow) && runs[pos + 3] >= narrow * 6)
            {
                if (digits.Length >= MinDigits)
                {
                    pos += 3;
                    break;
                }
            }

            if (pos + 10 >= count) return null;
            for (var k = 0; k < 5; k++)
            {
                bars[k] = runs[pos + 2 * k];
                spaces[k] = runs[pos + 2 * k + 1];
            }

            var a = Array.IndexOf(Patterns, Runs.WidestN(bars, 0, 5, 2, out _));
            var b = Array.IndexOf(Patterns, Runs.WidestN(spaces, 0, 5, 2, out _));
            if (a < 0 || b < 0) return null;
            digits.Append((char)('0' + a)).Append((char)('0' + b));
            pos += 10;
            if (digits.Length > 80) return null;
        }

        var text = digits.ToString();
        if (text.Length == 14 && options.Allows(BarcodeType.Itf14) && EanUpcDecoder.CheckDigitValid(text))
        {
            return new LinearMatch(BarcodeType.Itf14, text, "]I0", first, pos);
        }

        return options.Allows(BarcodeType.Itf) ? new LinearMatch(BarcodeType.Itf, text, "]I0", first, pos) : null;
    }

    private static bool IsStop(int[] runs, int pos, double narrow) =>
        runs[pos] >= narrow * 1.6 && Math.Abs(runs[pos + 1] - narrow) <= Math.Max(1.0, narrow * 0.5) && Math.Abs(runs[pos + 2] - narrow) <= Math.Max(1.0, narrow * 0.5);
}
