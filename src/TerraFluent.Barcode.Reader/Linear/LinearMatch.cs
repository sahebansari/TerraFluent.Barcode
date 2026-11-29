namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>A linear barcode decoded from one scan line.</summary>
internal sealed class LinearMatch
{
    public LinearMatch(BarcodeType type, string text, string symbologyIdentifier, int firstRun, int endRun, bool isGs1 = false)
    {
        Type = type;
        Text = text;
        SymbologyIdentifier = symbologyIdentifier;
        FirstRun = firstRun;
        EndRun = endRun;
        IsGs1 = isGs1;
    }

    public BarcodeType Type { get; }
    public string Text { get; }
    public string SymbologyIdentifier { get; }
    public bool IsGs1 { get; }

    /// <summary>The digits of an EAN-2 or EAN-5 add-on, if one was read.</summary>
    public string? AddOn { get; init; }

    /// <summary>Index of the first bar.</summary>
    public int FirstRun { get; }

    /// <summary>Index one past the last bar (the trailing quiet zone).</summary>
    public int EndRun { get; }
}

/// <summary>Reads one symbology from the bar and space widths of a scan line.</summary>
internal interface ILinearDecoder
{
    /// <summary>
    /// Looks for a symbol whose first bar is at an odd index at or after <paramref name="from"/>.
    /// Even indices are light runs (index 0 is the light run at the start of the line).
    /// </summary>
    LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options);
}

/// <summary>Width-matching helpers shared by the linear decoders.</summary>
internal static class Runs
{
    /// <summary>
    /// How far the runs from <paramref name="offset"/> are from the module
    /// widths in <paramref name="pattern"/>, after scaling them to <paramref name="modules"/>
    /// modules in total: the mean absolute difference per run, in modules.
    /// </summary>
    public static double Variance(int[] runs, int offset, IReadOnlyList<int> pattern, int modules)
    {
        var total = 0;
        for (var i = 0; i < pattern.Count; i++) total += runs[offset + i];
        if (total == 0) return double.MaxValue;
        var unit = (double)total / modules;
        double sum = 0, worst = 0;
        for (var i = 0; i < pattern.Count; i++)
        {
            var d = Math.Abs(runs[offset + i] / unit - pattern[i]);
            sum += d;
            worst = Math.Max(worst, d);
        }

        return worst > 0.8 ? double.MaxValue : sum / pattern.Count;
    }

    public static int Sum(int[] runs, int offset, int count)
    {
        var total = 0;
        for (var i = 0; i < count; i++) total += runs[offset + i];
        return total;
    }

    /// <summary>
    /// Classifies <paramref name="count"/> runs as narrow (0) or wide (1), as a bit pattern with
    /// the first run in the most significant bit. The threshold sits midway between the
    /// narrowest and widest runs. Returns -1 when the runs are all about the same width.
    /// </summary>
    public static int WideNarrow(int[] runs, int offset, int count, out double narrow, out double wide)
    {
        int min = int.MaxValue, max = 0;
        for (var i = 0; i < count; i++)
        {
            min = Math.Min(min, runs[offset + i]);
            max = Math.Max(max, runs[offset + i]);
        }

        narrow = min;
        wide = max;
        if (min == 0 || max < min * 1.6) return -1;
        var threshold = (min + max) / 2.0;
        var pattern = 0;
        int narrowSum = 0, narrowCount = 0, wideSum = 0, wideCount = 0;
        for (var i = 0; i < count; i++)
        {
            pattern <<= 1;
            if (runs[offset + i] > threshold)
            {
                pattern |= 1;
                wideSum += runs[offset + i];
                wideCount++;
            }
            else
            {
                narrowSum += runs[offset + i];
                narrowCount++;
            }
        }

        narrow = (double)narrowSum / narrowCount;
        wide = (double)wideSum / wideCount;
        return pattern;
    }

    /// <summary>Exactly <paramref name="wideCount"/> widest runs marked wide, or -1 if the split is unclear.</summary>
    public static int WidestN(int[] runs, int offset, int count, int wideCount, out double narrow)
    {
        var order = new int[count];
        for (var i = 0; i < count; i++) order[i] = i;
        Array.Sort(order, (a, b) => runs[offset + b].CompareTo(runs[offset + a]));
        var narrowest = runs[offset + order[count - 1]];
        var widestNarrow = runs[offset + order[wideCount]];
        var narrowestWide = runs[offset + order[wideCount - 1]];
        narrow = 0;
        for (var i = wideCount; i < count; i++) narrow += runs[offset + order[i]];
        narrow /= count - wideCount;
        if (narrowestWide < widestNarrow * 1.4 || narrowestWide < narrowest * 1.6) return -1;
        var pattern = 0;
        for (var i = 0; i < count; i++) pattern = (pattern << 1) | (runs[offset + i] >= narrowestWide ? 1 : 0);
        return pattern;
    }
}
