namespace TerraFluent.Barcode.Reader.Pdf417;

/// <summary>Looks up a codeword and its cluster from the 17 modules of a bar-space pattern.</summary>
internal static partial class Pdf417Patterns
{
    /// <summary>Pattern to cluster index (0, 1 or 2 for clusters 0, 3 and 6) times 1000 plus the codeword.</summary>
    /// <remarks>In a nested class so that it is built after <see cref="Patterns"/>, which is in another file.</remarks>
    private static class Table
    {
        public static readonly Dictionary<int, int> Lookup = Build();
    }

    private static Dictionary<int, int> Build()
    {
        var lookup = new Dictionary<int, int>(3 * 929);
        for (var cluster = 0; cluster < 3; cluster++)
        {
            for (var value = 0; value < 929; value++) lookup[Patterns[cluster][value]] = cluster * 1000 + value;
        }

        return lookup;
    }

    public static bool TryGet(int pattern, out int cluster, out int value)
    {
        if (Table.Lookup.TryGetValue(pattern, out var entry))
        {
            cluster = entry / 1000;
            value = entry % 1000;
            return true;
        }

        cluster = value = -1;
        return false;
    }

    /// <summary>
    /// Decodes the eight runs (bar first) at <paramref name="offset"/> as a codeword, by sampling
    /// the middle of each of 17 modules, then by rounding the widths if that fails.
    /// </summary>
    public static bool TryDecode(int[] runs, int offset, out int cluster, out int value)
    {
        var total = 0;
        for (var i = 0; i < 8; i++) total += runs[offset + i];
        cluster = value = -1;
        if (total < 17) return false;
        var unit = total / 17.0;

        var pattern = 0;
        var element = 0;
        double edge = runs[offset];
        for (var k = 0; k < 17; k++)
        {
            var centre = (k + 0.5) * unit;
            while (centre >= edge && element < 7) edge += runs[offset + ++element];
            pattern = (pattern << 1) | (element % 2 == 0 ? 1 : 0);
        }

        if (TryGet(pattern, out cluster, out value)) return true;

        // Round each width to whole modules (1-6), then fix the total at 17 by adjusting the widths rounded furthest.
        var modules = new int[8];
        var error = new double[8];
        var sum = 0;
        for (var i = 0; i < 8; i++)
        {
            var exact = runs[offset + i] / unit;
            modules[i] = Math.Max(1, Math.Min(6, (int)Math.Round(exact)));
            error[i] = exact - modules[i];
            sum += modules[i];
        }

        while (sum != 17)
        {
            var best = -1;
            for (var i = 0; i < 8; i++)
            {
                if (sum < 17 ? modules[i] >= 6 : modules[i] <= 1) continue;
                if (best < 0 || (sum < 17 ? error[i] > error[best] : error[i] < error[best])) best = i;
            }

            if (best < 0) return false;
            var delta = sum < 17 ? 1 : -1;
            modules[best] += delta;
            error[best] -= delta;
            sum += delta;
        }

        pattern = 0;
        for (var i = 0; i < 8; i++)
        {
            for (var m = 0; m < modules[i]; m++) pattern = (pattern << 1) | (i % 2 == 0 ? 1 : 0);
        }

        return TryGet(pattern, out cluster, out value);
    }
}
