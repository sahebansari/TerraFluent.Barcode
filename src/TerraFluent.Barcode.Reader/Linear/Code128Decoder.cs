using System.Text;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>Code 128 and GS1-128 (ISO/IEC 15417).</summary>
internal sealed class Code128Decoder : ILinearDecoder
{
    // Bar/space module widths of symbol values 0-105; 106 is the stop character without its final bar.
    private static readonly int[][] Patterns = new[]
    {
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "233111",
    }.Select(p => p.Select(c => c - '0').ToArray()).ToArray();

    private const int StartA = 103, StartB = 104, StartC = 105, Stop = 106;
    private const int CodeA = 101, CodeB = 100, CodeC = 99, Shift = 98, Fnc1 = 102, Fnc2 = 97, Fnc3 = 96;
    private const double MaxVariance = 0.25;

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        for (var i = from | 1; i + 6 + 7 < count; i += 2)
        {
            var start = Match(runs, i, StartA, StartC);
            if (start < 0) continue;
            var unit = Runs.Sum(runs, i, 6) / 11.0;
            if (runs[i - 1] < unit * 5) continue; // quiet zone (10 modules nominal)
            var match = DecodeFrom(runs, count, i, start, unit);
            if (match is not null) return match;
        }

        return null;
    }

    private static int Match(int[] runs, int offset, int first, int last)
    {
        var best = -1;
        var bestVariance = MaxVariance;
        for (var v = first; v <= last; v++)
        {
            var variance = Runs.Variance(runs, offset, Patterns[v], 11);
            if (variance < bestVariance)
            {
                bestVariance = variance;
                best = v;
            }
        }

        return best;
    }

    private static LinearMatch? DecodeFrom(int[] runs, int count, int first, int start, double unit)
    {
        var values = new List<int> { start };
        var pos = first + 6;
        while (true)
        {
            if (pos + 6 >= count) return null;
            var v = Match(runs, pos, 0, Stop);
            if (v < 0) return null;
            if (v == Stop)
            {
                // The stop character ends with a 2-module bar, then the quiet zone.
                var finalBar = runs[pos + 6] / unit;
                if (finalBar < 1.3 || finalBar > 2.8) return null;
                if (pos + 7 >= count || runs[pos + 7] < unit * 5) return null;
                pos += 7;
                break;
            }

            if (v >= StartA) return null;
            values.Add(v);
            pos += 6;
            if (values.Count > 300) return null;
        }

        if (values.Count < 3) return null; // start, at least one data character, check character
        var sum = values[0];
        for (var i = 1; i < values.Count - 1; i++) sum += i * values[i];
        if (sum % 103 != values[values.Count - 1]) return null;

        var text = Interpret(values, out var gs1);
        if (text is null) return null;
        return new LinearMatch(gs1 ? BarcodeType.Gs1Code128 : BarcodeType.Code128, text, gs1 ? "]C1" : "]C0", first, pos, gs1);
    }

    private enum Set { A, B, C }

    private static string? Interpret(List<int> values, out bool gs1)
    {
        gs1 = false;
        var text = new StringBuilder();
        var set = values[0] switch { StartA => Set.A, StartB => Set.B, _ => Set.C };
        var shifted = false;
        bool fnc4Latched = false, fnc4Once = false;
        var lastFnc4Value = -2;

        for (var i = 1; i < values.Count - 1; i++)
        {
            var v = values[i];
            var current = set;
            if (shifted)
            {
                current = set == Set.A ? Set.B : Set.A;
                shifted = false;
            }

            if (v == Fnc1)
            {
                if (i == 1) gs1 = true;
                else text.Append('\u001D');
                continue;
            }

            if (current == Set.C)
            {
                switch (v)
                {
                    case < 100:
                        text.Append((char)('0' + v / 10)).Append((char)('0' + v % 10));
                        break;
                    case CodeB:
                        set = Set.B;
                        break;
                    case CodeA:
                        set = Set.A;
                        break;
                    default:
                        return null;
                }

                continue;
            }

            // Sets A and B.
            var isFnc4 = (current == Set.A && v == 101) || (current == Set.B && v == 100);
            if (isFnc4)
            {
                // Two FNC4s in a row latch extended ASCII on or off; one shifts the next character.
                if (lastFnc4Value == i - 1)
                {
                    fnc4Latched = !fnc4Latched;
                    fnc4Once = false;
                    lastFnc4Value = -2;
                }
                else
                {
                    fnc4Once = true;
                    lastFnc4Value = i;
                }

                continue;
            }

            int? ch = null;
            switch (v)
            {
                case < 64:
                    ch = v + 32;
                    break;
                case < 96:
                    ch = current == Set.A ? v - 64 : v + 32;
                    break;
                case Fnc3:
                case Fnc2:
                    break; // reader programming and message append: no data
                case Shift:
                    shifted = true;
                    break;
                case CodeC:
                    set = Set.C;
                    break;
                case CodeA:
                    set = Set.A; // in set B (in set A, 101 is FNC4, handled above)
                    break;
                case CodeB:
                    set = Set.B; // in set A
                    break;
                default:
                    return null;
            }

            if (ch is int c)
            {
                // A single FNC4 inside a latched run cancels the latch for one character.
                if (fnc4Latched != fnc4Once) c += 128;
                fnc4Once = false;
                text.Append((char)c);
            }
        }

        return text.ToString();
    }
}
