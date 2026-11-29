using System.Globalization;
using static TerraFluent.Barcode.Reader.Linear.DataBarCharacters;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// GS1 DataBar Omnidirectional and GS1 DataBar Limited (ISO/IEC 24724), single row: a GTIN-14
/// in data characters whose widths come from the (n, k) width enumeration. Omnidirectional
/// has two finder patterns, which name a modulo 79 checksum of the characters; Limited has a
/// check character for a modulo 89 checksum.
/// </summary>
internal sealed class DataBarDecoder : ILinearDecoder
{
    // ISO/IEC 24724 Table 3: outside characters (16 modules).
    private static readonly Group[] Outside =
    {
        new(160, 12, 4, 8, 1, 161, 1, 0),
        new(960, 10, 6, 6, 3, 80, 10, 161),
        new(2014, 8, 8, 4, 5, 31, 34, 961),
        new(2714, 6, 10, 3, 6, 10, 70, 2015),
        new(2840, 4, 12, 1, 8, 1, 126, 2715),
    };

    // ISO/IEC 24724 Table 4: inside characters (15 modules).
    private static readonly Group[] Inside =
    {
        new(335, 5, 10, 2, 7, 4, 84, 0),
        new(1035, 7, 8, 4, 5, 20, 35, 336),
        new(1515, 9, 6, 6, 3, 48, 10, 1036),
        new(1596, 11, 4, 8, 1, 81, 1, 1516),
    };

    // ISO/IEC 24724 Table 6: DataBar Limited characters (26 modules, seven bars and seven spaces).
    private static readonly Group[] Limited =
    {
        new(183063, 17, 9, 6, 3, 6538, 28, 0),
        new(820063, 13, 13, 5, 4, 875, 728, 183064),
        new(1000775, 9, 17, 3, 6, 28, 6454, 820064),
        new(1491020, 15, 11, 5, 4, 2415, 203, 1000776),
        new(1979844, 11, 15, 4, 5, 203, 2408, 1491021),
        new(1996938, 19, 7, 8, 1, 17094, 1, 1979845),
        new(2013570, 7, 19, 1, 8, 1, 16632, 1996939),
    };

    // ISO/IEC 24724 Table 5: the nine DataBar Omnidirectional finder patterns.
    private static readonly int[][] Finders =
    {
        new[] { 3, 8, 2, 1, 1 },
        new[] { 3, 5, 5, 1, 1 },
        new[] { 3, 3, 7, 1, 1 },
        new[] { 3, 1, 9, 1, 1 },
        new[] { 2, 7, 4, 1, 1 },
        new[] { 2, 5, 6, 1, 1 },
        new[] { 2, 3, 8, 1, 1 },
        new[] { 1, 5, 7, 1, 1 },
        new[] { 1, 3, 9, 1, 1 },
    };

    // ISO/IEC 24724 Table 8: the 89 DataBar Limited check character patterns (14 elements, 18 modules), by checksum.
    private static readonly byte[] LimitedCheckPatterns =
    {
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 3, 3, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 3, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 3, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 2, 1, 2, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 3, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 3, 2, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 1, 1, 2, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 2, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 3, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 1, 1, 1, 3, 2, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 1, 1, 2, 3, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 2, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 2, 1, 2, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 3, 1, 1, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 3, 2, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 1, 1, 2, 3, 1, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 2, 1, 1, 3, 1, 1, 1,
        1, 2, 1, 1, 1, 2, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 2, 1, 2, 1, 1, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 3, 1, 1, 1, 1, 1, 1, 1, 1, 3, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 2, 3, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 2, 2, 1, 2, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 3, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 1, 2, 1, 2, 2, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 1, 2, 2, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 2, 1, 2, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 3, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 1, 2, 1, 2, 2, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 2, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 2, 1, 2, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 3, 1, 1, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 1, 2, 1, 2, 2, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 2, 2, 1, 2, 1, 1, 1,
        1, 2, 1, 1, 1, 2, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 2, 1, 2, 1, 1, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 3, 1, 1, 1, 1, 1, 1, 2, 1, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 3, 1, 1, 3, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 3, 2, 1, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 2, 3, 1, 1, 2, 1, 1,
        1, 1, 1, 2, 1, 1, 1, 1, 3, 1, 1, 2, 1, 1,
        1, 2, 1, 1, 1, 1, 1, 1, 3, 1, 1, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 2, 3, 1, 1,
        1, 1, 1, 1, 1, 1, 2, 1, 1, 2, 2, 2, 1, 1,
        1, 1, 1, 1, 1, 1, 2, 1, 1, 3, 2, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 2, 2, 1, 1, 2, 2, 1, 1,
        1, 1, 1, 2, 1, 1, 2, 1, 1, 1, 2, 2, 1, 1,
        1, 1, 1, 2, 1, 1, 2, 1, 1, 2, 2, 1, 1, 1,
        1, 1, 1, 2, 1, 1, 2, 2, 1, 1, 2, 1, 1, 1,
        1, 1, 1, 2, 1, 2, 2, 1, 1, 1, 2, 1, 1, 1,
        1, 1, 1, 3, 1, 1, 2, 1, 1, 1, 2, 1, 1, 1,
        1, 2, 1, 1, 1, 1, 2, 1, 1, 1, 2, 2, 1, 1,
        1, 2, 1, 1, 1, 1, 2, 1, 1, 2, 2, 1, 1, 1,
        1, 2, 1, 2, 1, 1, 2, 1, 1, 1, 2, 1, 1, 1,
        1, 1, 1, 1, 2, 1, 1, 1, 1, 1, 2, 3, 1, 1,
        1, 1, 1, 1, 2, 1, 1, 1, 1, 2, 2, 2, 1, 1,
        1, 1, 1, 1, 2, 1, 1, 1, 1, 3, 2, 1, 1, 1,
        1, 1, 1, 1, 2, 1, 1, 2, 1, 1, 2, 2, 1, 1,
        1, 1, 1, 1, 2, 1, 1, 2, 1, 2, 2, 1, 1, 1,
        1, 1, 1, 1, 2, 2, 1, 1, 1, 1, 2, 2, 1, 1,
        1, 2, 1, 1, 2, 1, 1, 1, 1, 1, 2, 2, 1, 1,
        1, 2, 1, 1, 2, 1, 1, 1, 1, 2, 2, 1, 1, 1,
        1, 2, 1, 1, 2, 1, 1, 2, 1, 1, 2, 1, 1, 1,
        1, 2, 1, 1, 2, 2, 1, 1, 1, 1, 2, 1, 1, 1,
        1, 2, 1, 2, 2, 1, 1, 1, 1, 1, 2, 1, 1, 1,
        1, 3, 1, 1, 2, 1, 1, 1, 1, 1, 2, 1, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 2, 3, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 1, 1, 3, 2, 1, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 2, 1, 1, 2, 2, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 2, 1, 2, 2, 1, 1, 1,
        1, 1, 2, 1, 1, 1, 1, 3, 1, 1, 2, 1, 1, 1,
        1, 1, 2, 1, 1, 2, 1, 1, 1, 1, 2, 2, 1, 1,
        1, 1, 2, 1, 1, 2, 1, 1, 1, 2, 2, 1, 1, 1,
        1, 1, 2, 2, 1, 1, 1, 1, 1, 1, 2, 2, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 1, 1, 3, 2, 1, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 2, 1, 1, 2, 2, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 2, 1, 2, 2, 1, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 3, 1, 1, 2, 1, 1, 1,
        2, 1, 1, 1, 1, 2, 1, 1, 1, 2, 2, 1, 1, 1,
        2, 1, 1, 1, 1, 2, 1, 2, 1, 1, 2, 1, 1, 1,
        2, 1, 1, 2, 1, 1, 1, 1, 1, 2, 2, 1, 1, 1,
        2, 1, 1, 1, 1, 1, 1, 1, 2, 2, 1, 2, 1, 1,
    };

    private const long LimitedMax = 1_999_999_999_999;

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        var omni = options.Allows(BarcodeType.Gs1DataBar);
        var limited = options.Allows(BarcodeType.Gs1DataBarLimited);
        if (count < 47) return null;
        var prefix = new int[count + 1];
        for (var i = 0; i < count; i++) prefix[i + 1] = prefix[i] + runs[i];
        for (var g = from | 1; g + 45 < count; g += 2)
        {
            // Elements e1 to e45 (runs g to g + 44) span 95 modules in Omnidirectional, 73 in Limited.
            var span = prefix[g + 45] - prefix[g];
            if (omni)
            {
                var unit = span / 95.0;
                if (Guards(runs, g, unit) && runs[g + 45] >= unit * 0.7 && Spans(prefix, unit, g + 1, 8, 16, 5, 15, 8, 15, 8, 15, 5, 15, 8, 16))
                {
                    var match = Omnidirectional(runs, g);
                    if (match is not null) return match;
                }
            }

            if (limited)
            {
                var unit = span / 73.0;
                if (Guards(runs, g, unit) && runs[g + 45] >= unit * 3 && Spans(prefix, unit, g + 1, 14, 26, 14, 18, 14, 26))
                {
                    var match = LimitedSymbol(runs, g);
                    if (match is not null) return match;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Guard bar at run <paramref name="g"/>; then character 1, the left finder, character 2
    /// reversed, character 4, the right finder reversed, character 3 reversed, and the guard.
    /// </summary>
    private static LinearMatch? Omnidirectional(int[] runs, int g)
    {
        var leftFinder = FinderIndex(runs, g + 9, reversed: false);
        if (leftFinder < 0) return null;
        var rightFinder = FinderIndex(runs, g + 30, reversed: true);
        if (rightFinder < 0) return null;

        var c1 = Value(Elements(runs, g + 1, 8, false), 16, Outside, oddFromQuotient: true, oddNoNarrow: true);
        var c2 = Value(Elements(runs, g + 14, 8, true), 15, Inside, oddFromQuotient: false, oddNoNarrow: false);
        var c4 = Value(Elements(runs, g + 22, 8, false), 15, Inside, oddFromQuotient: false, oddNoNarrow: false);
        var c3 = Value(Elements(runs, g + 35, 8, true), 16, Outside, oddFromQuotient: true, oddNoNarrow: true);
        if (c1 < 0 || c2 < 0 || c3 < 0 || c4 < 0) return null;

        // The finders name the checksum: weights 3^i mod 79 over the 32 elements, characters 1 to 4.
        var checksum = 0;
        var weight = 1;
        foreach (var (value, outside) in new[] { (c1, true), (c2, false), (c3, true), (c4, false) })
        {
            foreach (var width in CharacterWidths(value, outside))
            {
                checksum += width * weight;
                weight = weight * 3 % 79;
            }
        }

        checksum %= 79;
        if (checksum >= 8) checksum++;
        if (checksum >= 72) checksum++;
        if (checksum / 9 != leftFinder || checksum % 9 != rightFinder) return null;

        var number = ((long)c1 * 1597 + c2) * 4537077 + (long)c3 * 1597 + c4;
        if (number > 9_999_999_999_999) return null;
        return Match(BarcodeType.Gs1DataBar, number, g, g + 45);
    }

    /// <summary>Guard bar at run <paramref name="g"/>; then the left character, the check character, the right character and the guard.</summary>
    private static LinearMatch? LimitedSymbol(int[] runs, int g)
    {
        var left = Value(Elements(runs, g + 1, 14, false), 26, Limited, oddFromQuotient: true, oddNoNarrow: true);
        if (left < 0) return null;
        var right = Value(Elements(runs, g + 29, 14, false), 26, Limited, oddFromQuotient: true, oddNoNarrow: true);
        if (right < 0) return null;

        // Weights 3^i mod 89 over the 28 elements of both characters.
        var checksum = 0;
        var weight = 1;
        foreach (var width in LimitedWidths(left).Concat(LimitedWidths(right)))
        {
            checksum += width * weight;
            weight = weight * 3 % 89;
        }

        checksum %= 89;
        var check = new int[14];
        for (var i = 0; i < 14; i++) check[i] = LimitedCheckPatterns[checksum * 14 + i];
        if (Runs.Variance(runs, g + 15, check, 18) > 0.3) return null;

        var number = (long)left * 2013571 + right;
        if (number > LimitedMax) return null;
        return Match(BarcodeType.Gs1DataBarLimited, number, g, g + 45);
    }

    /// <summary>The guard bar at <paramref name="g"/> and the guard space and bar at the end, a module each, with light before.</summary>
    private static bool Guards(int[] runs, int g, double unit) =>
        Near(runs[g], unit) && Near(runs[g + 43], unit) && Near(runs[g + 44], unit) && runs[g - 1] >= unit * 0.7;

    /// <summary>Whether consecutive groups of runs from <paramref name="start"/> (pairs of run count and modules) have about their widths.</summary>
    private static bool Spans(int[] prefix, double unit, int start, params int[] groups)
    {
        for (var i = 0; i < groups.Length; i += 2)
        {
            var modules = (prefix[start + groups[i]] - prefix[start]) / unit;
            if (Math.Abs(modules - groups[i + 1]) > groups[i + 1] * 0.15 + 0.5) return false;
            start += groups[i];
        }

        return true;
    }

    private static bool Near(int run, double unit) => run > unit * 0.4 && run < unit * 1.8;

    private static int FinderIndex(int[] runs, int offset, bool reversed)
    {
        var best = -1;
        var bestVariance = 0.3;
        for (var i = 0; i < Finders.Length; i++)
        {
            var p = reversed ? Enumerable.Reverse(Finders[i]).ToArray() : Finders[i];
            var v = Runs.Variance(runs, offset, p, 15);
            if (v < bestVariance)
            {
                bestVariance = v;
                best = i;
            }
        }

        return best;
    }

    private static int[] CharacterWidths(int value, bool outside)
    {
        foreach (var g in outside ? Outside : Inside)
        {
            if (value > g.Last) continue;
            var v = value - g.First;
            int odd = outside ? v / g.EvenCount : v % g.OddCount, even = outside ? v % g.EvenCount : v / g.OddCount;
            return Interleave(Widths(odd, g.OddModules, 4, g.OddWidest, outside), Widths(even, g.EvenModules, 4, g.EvenWidest, !outside));
        }

        throw new InvalidOperationException("Character value out of range.");
    }

    private static int[] LimitedWidths(int value)
    {
        foreach (var g in Limited)
        {
            if (value > g.Last) continue;
            var v = value - g.First;
            return Interleave(Widths(v / g.EvenCount, g.OddModules, 7, g.OddWidest, true), Widths(v % g.EvenCount, g.EvenModules, 7, g.EvenWidest, false));
        }

        throw new InvalidOperationException("Character value out of range.");
    }

    private static int[] Interleave(int[] odd, int[] even)
    {
        var result = new int[odd.Length * 2];
        for (var i = 0; i < odd.Length; i++)
        {
            result[2 * i] = odd[i];
            result[2 * i + 1] = even[i];
        }

        return result;
    }

    private static LinearMatch Match(BarcodeType type, long number, int first, int end)
    {
        var digits = number.ToString("D13", CultureInfo.InvariantCulture);
        return new LinearMatch(type, "01" + digits + CheckDigit(digits), "]e0", first, end, isGs1: true);
    }

    /// <summary>The GS1 modulo 10 check digit: weights 3 and 1 from the right.</summary>
    internal static char CheckDigit(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++) sum += (digits[digits.Length - 1 - i] - '0') * (i % 2 == 0 ? 3 : 1);
        return (char)('0' + (10 - sum % 10) % 10);
    }
}
