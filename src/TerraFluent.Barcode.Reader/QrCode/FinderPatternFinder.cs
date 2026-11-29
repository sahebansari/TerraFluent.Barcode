using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Finds QR code finder patterns: dark-light-dark-light-dark runs in the ratio
/// 1:1:3:1:1, confirmed across the centre both horizontally and vertically
/// (the reference decode algorithm of ISO/IEC 18004 Annex B).
/// </summary>
internal static class FinderPatternFinder
{
    internal sealed class Candidate
    {
        public Candidate(double x, double y, double moduleSize)
        {
            X = x;
            Y = y;
            ModuleSize = moduleSize;
            Count = 1;
        }

        public double X { get; private set; }
        public double Y { get; private set; }
        public double ModuleSize { get; private set; }
        public int Count { get; private set; }

        public bool IsNear(double x, double y, double moduleSize)
        {
            if (Math.Abs(x - X) > ModuleSize * 2 || Math.Abs(y - Y) > ModuleSize * 2) return false;
            var ratio = moduleSize / ModuleSize;
            return ratio > 0.6 && ratio < 1.6;
        }

        public void Merge(double x, double y, double moduleSize)
        {
            var n = Count;
            X = (X * n + x) / (n + 1);
            Y = (Y * n + y) / (n + 1);
            ModuleSize = (ModuleSize * n + moduleSize) / (n + 1);
            Count = n + 1;
        }
    }

    public static List<Candidate> Find(BitImage image, bool tryHarder)
    {
        var candidates = new List<Candidate>();
        var step = tryHarder ? 1 : Math.Max(1, image.Height / 600);
        var runs = new int[5];
        for (var y = 0; y < image.Height; y += step)
        {
            // Runs of the current row: count of the current run and the four before it.
            var state = 0;
            Array.Clear(runs, 0, 5);
            var x = 0;
            while (x < image.Width && !image[x, y]) x++; // skip leading light pixels

            for (; x < image.Width; x++)
            {
                var dark = image[x, y];
                if (dark == ((state & 1) == 0))
                {
                    runs[state]++;
                    continue;
                }

                // Colour changed.
                if (state < 4)
                {
                    state++;
                    runs[state]++;
                    continue;
                }

                // state 4 (dark) ends: test the five runs, then slide by two.
                if (IsFinderRatio(runs)) TryAdd(image, candidates, runs, x, y);
                runs[0] = runs[2];
                runs[1] = runs[3];
                runs[2] = runs[4];
                runs[3] = 1;
                runs[4] = 0;
                state = 3;
            }

            if (state == 4 && IsFinderRatio(runs)) TryAdd(image, candidates, runs, image.Width, y);
        }

        return candidates;
    }

    internal static bool IsFinderRatio(int[] runs)
    {
        var total = 0;
        for (var i = 0; i < 5; i++)
        {
            if (runs[i] == 0) return false;
            total += runs[i];
        }

        if (total < 7) return false;
        var module = total / 7.0;
        var tolerance = module / 2;
        return Math.Abs(module - runs[0]) < tolerance
            && Math.Abs(module - runs[1]) < tolerance
            && Math.Abs(3 * module - runs[2]) < 3 * tolerance
            && Math.Abs(module - runs[3]) < tolerance
            && Math.Abs(module - runs[4]) < tolerance;
    }

    private static void TryAdd(BitImage image, List<Candidate> candidates, int[] runs, int endX, int y)
    {
        var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
        var centerX = endX - runs[4] - runs[3] - runs[2] / 2.0;
        var centerY = CrossCheck(image, (int)centerX, y, total, vertical: true);
        if (centerY is null) return;
        var refinedX = CrossCheck(image, (int)centerX, (int)centerY.Value, total, vertical: false);
        if (refinedX is null) return;
        var verticalTotal = MeasureTotal(image, (int)refinedX.Value, (int)centerY.Value, vertical: true);
        var horizontalTotal = MeasureTotal(image, (int)refinedX.Value, (int)centerY.Value, vertical: false);
        var moduleSize = (verticalTotal + horizontalTotal) / 14.0;
        if (moduleSize <= 0) moduleSize = total / 7.0;

        foreach (var c in candidates)
        {
            if (c.IsNear(refinedX.Value, centerY.Value, moduleSize))
            {
                c.Merge(refinedX.Value, centerY.Value, moduleSize);
                return;
            }
        }

        candidates.Add(new Candidate(refinedX.Value, centerY.Value, moduleSize));
    }

    /// <summary>
    /// Walks out from (x, y) along a column (or row) and checks for 1:1:3:1:1 there,
    /// with a total length close to <paramref name="originalTotal"/>. Returns the centre.
    /// </summary>
    private static double? CrossCheck(BitImage image, int x, int y, int originalTotal, bool vertical)
    {
        var runs = new int[5];
        if (!Walk(image, x, y, vertical, runs, originalTotal * 2, out var start)) return null;
        var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
        if (5 * Math.Abs(total - originalTotal) >= 2 * originalTotal) return null;
        if (!IsFinderRatio(runs)) return null;
        return start + runs[0] + runs[1] + runs[2] / 2.0;
    }

    private static int MeasureTotal(BitImage image, int x, int y, bool vertical)
    {
        var runs = new int[5];
        if (!Walk(image, x, y, vertical, runs, int.MaxValue, out _)) return 0;
        return runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
    }

    /// <summary>
    /// From a point in the centre square, measures the centre run and the two runs on
    /// each side. <paramref name="start"/> is where the first run begins.
    /// </summary>
    private static bool Walk(BitImage image, int x, int y, bool vertical, int[] runs, int maxRun, out int start)
    {
        start = 0;
        var limit = vertical ? image.Height : image.Width;
        var pos = vertical ? y : x;
        bool At(int p) => vertical ? image[x, p] : image[p, y];
        if (pos < 0 || pos >= limit || !At(pos)) return false;

        // Backwards: centre (dark), light, dark.
        var p = pos;
        while (p >= 0 && At(p)) { runs[2]++; p--; }
        while (p >= 0 && !At(p) && runs[1] <= maxRun) { runs[1]++; p--; }
        if (p < 0 || runs[1] > maxRun) return false;
        while (p >= 0 && At(p) && runs[0] <= maxRun) { runs[0]++; p--; }
        if (runs[0] > maxRun) return false;
        start = p + 1;

        // Forwards.
        p = pos + 1;
        while (p < limit && At(p)) { runs[2]++; p++; }
        while (p < limit && !At(p) && runs[3] <= maxRun) { runs[3]++; p++; }
        if (p >= limit || runs[3] > maxRun) return false;
        while (p < limit && At(p) && runs[4] <= maxRun) { runs[4]++; p++; }
        return runs[4] <= maxRun;
    }
}
