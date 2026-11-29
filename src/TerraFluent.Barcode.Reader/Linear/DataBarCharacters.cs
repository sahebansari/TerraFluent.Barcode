namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// The GS1 DataBar data characters (ISO/IEC 24724): the (n, k) width enumeration of Annex B,
/// and the measured element widths of a character turned back into its value.
/// </summary>
internal static class DataBarCharacters
{
    /// <summary>A character group: last value, odd and even module totals, widest odd and even element, odd and even combination counts, first value.</summary>
    internal readonly struct Group
    {
        public Group(int last, int oddModules, int evenModules, int oddWidest, int evenWidest, int oddCount, int evenCount, int first)
        {
            Last = last;
            OddModules = oddModules;
            EvenModules = evenModules;
            OddWidest = oddWidest;
            EvenWidest = evenWidest;
            OddCount = oddCount;
            EvenCount = evenCount;
            First = first;
        }

        public int Last { get; }
        public int OddModules { get; }
        public int EvenModules { get; }
        public int OddWidest { get; }
        public int EvenWidest { get; }
        public int OddCount { get; }
        public int EvenCount { get; }
        public int First { get; }
    }

    /// <summary>
    /// The value of a character from its element widths in pixels, odd element first;
    /// -1 if they fit no group well. <paramref name="oddFromQuotient"/>: the value is
    /// first + odd x even count + even (else first + even x odd count + odd).
    /// </summary>
    public static int Value(double[] elements, int modules, Group[] groups, bool oddFromQuotient, bool oddNoNarrow)
    {
        var count = elements.Length / 2;
        double total = 0;
        foreach (var e in elements) total += e;
        if (total <= 0) return -1;
        var scale = modules / total;
        var odd = new double[count];
        var even = new double[count];
        for (var i = 0; i < count; i++)
        {
            odd[i] = elements[2 * i] * scale;
            even[i] = elements[2 * i + 1] * scale;
        }

        var best = -1;
        var bestCost = 0.45 * elements.Length; // mean error per element below 0.45 modules
        foreach (var g in groups)
        {
            var oddWidths = RoundTo(odd, g.OddModules);
            var evenWidths = RoundTo(even, g.EvenModules);
            if (oddWidths is null || evenWidths is null) continue;
            if (oddWidths.Max() > g.OddWidest || evenWidths.Max() > g.EvenWidest) continue;
            double cost = 0, worst = 0;
            for (var i = 0; i < count; i++)
            {
                var a = Math.Abs(odd[i] - oddWidths[i]);
                var b = Math.Abs(even[i] - evenWidths[i]);
                cost += a + b;
                worst = Math.Max(worst, Math.Max(a, b));
            }

            if (cost >= bestCost || worst > 0.85) continue;
            var oddValue = WidthsValue(oddWidths, g.OddWidest, oddNoNarrow);
            var evenValue = WidthsValue(evenWidths, g.EvenWidest, !oddNoNarrow);
            if (oddValue < 0 || evenValue < 0 || oddValue >= g.OddCount || evenValue >= g.EvenCount) continue;
            if (!Widths(oddValue, g.OddModules, count, g.OddWidest, oddNoNarrow).AsEnumerable().SequenceEqual(oddWidths)) continue;
            if (!Widths(evenValue, g.EvenModules, count, g.EvenWidest, !oddNoNarrow).AsEnumerable().SequenceEqual(evenWidths)) continue;
            var value = g.First + (oddFromQuotient ? oddValue * g.EvenCount + evenValue : evenValue * g.OddCount + oddValue);
            if (value > g.Last) continue;
            best = value;
            bestCost = cost;
        }

        return best;
    }

    /// <summary>Integer widths of at least 1 adding up to <paramref name="target"/>, as close to <paramref name="x"/> as rounding allows.</summary>
    private static int[]? RoundTo(double[] x, int target)
    {
        var n = x.Length;
        if (target < n) return null;
        double sum = 0;
        foreach (var v in x) sum += v;
        var k = target / sum; // scale the group to its own total first: a uniform error over the group is not a width error
        if (Math.Abs(k - 1) > 0.35) return null;
        var w = new int[n];
        var total = 0;
        for (var i = 0; i < n; i++)
        {
            w[i] = Math.Max(1, (int)Math.Round(x[i] * k));
            total += w[i];
        }

        while (total != target)
        {
            var pick = -1;
            var bestGap = double.MaxValue;
            for (var i = 0; i < n; i++)
            {
                // Grow the element most under its measured width, or shrink the one most over it.
                var gap = total < target ? w[i] - x[i] * k : x[i] * k - w[i];
                if (total > target && w[i] == 1) continue;
                if (gap < bestGap)
                {
                    bestGap = gap;
                    pick = i;
                }
            }

            if (pick < 0) return null;
            w[pick] += total < target ? 1 : -1;
            total += total < target ? 1 : -1;
        }

        return w;
    }

    /// <summary>
    /// The value the width enumeration gives these widths (the inverse of <see cref="Widths"/>), or -1
    /// if no value gives them: an element wider than <paramref name="maxWidth"/>, or none narrow when one must be.
    /// </summary>
    public static int WidthsValue(int[] widths, int maxWidth, bool noNarrow)
    {
        var elements = widths.Length;
        var n = 0;
        foreach (var width in widths)
        {
            if (width < 1 || width > maxWidth) return -1;
            n += width;
        }

        if (!noNarrow && Array.IndexOf(widths, 1) < 0) return -1;
        var value = 0;
        var narrowMask = 0;
        for (var bar = 0; bar < elements - 1; bar++)
        {
            int width;
            narrowMask |= 1 << bar;
            for (width = 1; width < widths[bar]; width++, narrowMask &= ~(1 << bar))
            {
                value += Combinations(width, n, elements, bar, maxWidth, noNarrow, narrowMask);
            }

            n -= width;
        }

        return value;
    }

    /// <summary>Widths of <paramref name="elements"/> elements spanning <paramref name="modules"/> modules for <paramref name="value"/> (ISO/IEC 24724 Annex B).</summary>
    public static int[] Widths(int value, int modules, int elements, int maxWidth, bool noNarrow)
    {
        var widths = new int[elements];
        var narrowMask = 0;
        var n = modules;
        int bar;
        for (bar = 0; bar < elements - 1; bar++)
        {
            int width;
            var subValue = 0;
            narrowMask |= 1 << bar;
            for (width = 1; ; width++, narrowMask &= ~(1 << bar))
            {
                subValue = Combinations(width, n, elements, bar, maxWidth, noNarrow, narrowMask);
                value -= subValue;
                if (value < 0) break;
            }

            value += subValue;
            n -= width;
            widths[bar] = width;
        }

        widths[bar] = n;
        return widths;
    }

    /// <summary>How many width combinations of the remaining elements follow element <paramref name="bar"/> being <paramref name="width"/> wide.</summary>
    private static int Combinations(int width, int n, int elements, int bar, int maxWidth, bool noNarrow, int narrowMask)
    {
        var subValue = Binomial(n - width - 1, elements - bar - 2);

        // Less those where no remaining element is narrow, if one must be.
        if (!noNarrow && narrowMask == 0 && n - width - (elements - bar - 1) >= elements - bar - 1)
        {
            subValue -= Binomial(n - width - (elements - bar), elements - bar - 2);
        }

        // Less those where a remaining element is wider than maxWidth.
        if (elements - bar - 1 > 1)
        {
            var lessValue = 0;
            for (var widest = n - width - (elements - bar - 2); widest > maxWidth; widest--)
            {
                lessValue += Binomial(n - width - widest - 1, elements - bar - 3);
            }

            subValue -= lessValue * (elements - 1 - bar);
        }
        else if (n - width > maxWidth)
        {
            subValue--;
        }

        return subValue;
    }

    private static int Binomial(int n, int r)
    {
        if (r < 0 || n < r) return 0;
        long value = 1;
        r = Math.Min(r, n - r);
        for (var i = 1; i <= r; i++) value = value * (n - r + i) / i;
        return (int)value;
    }

    /// <summary>The pixel widths of <paramref name="count"/> runs from <paramref name="offset"/>, optionally in reverse order.</summary>
    public static double[] Elements(int[] runs, int offset, int count, bool reversed)
    {
        var e = new double[count];
        for (var i = 0; i < count; i++) e[i] = runs[offset + (reversed ? count - 1 - i : i)];
        return e;
    }

    /// <summary>Whether the runs from <paramref name="offset"/> match <paramref name="pattern"/> (optionally reversed) closely enough.</summary>
    public static bool Matches(int[] runs, int offset, int[] pattern, bool reversed, double maxVariance = 0.3)
    {
        var p = reversed ? Enumerable.Reverse(pattern).ToArray() : pattern;
        return Runs.Variance(runs, offset, p, p.Sum()) < maxVariance;
    }
}
