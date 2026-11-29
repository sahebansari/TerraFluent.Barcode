using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using TerraFluent.Barcode.Reader.Linear;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Pdf417;

/// <summary>
/// Finds PDF417 symbols at any rotation. Sparse scan lines at a few angles look for the
/// start and stop patterns; their bars run the full height of the symbol, so the points
/// where they are found lie on a line that gives the symbol's tilt. Dense lines are then
/// scanned along the rows. Each line reads codewords from the start pattern forwards and
/// from the stop pattern backwards; the row indicators give the row number, size and
/// error-correction level, and each codeword's cluster tracks the row as a line drifts
/// across rows. Codewords are voted into a matrix and corrected by Reed-Solomon.
/// </summary>
internal static class Pdf417Reader
{
    private static readonly int[] StartPattern = { 8, 1, 1, 1, 1, 1, 1, 3 };
    private static readonly int[] StopPattern = { 7, 1, 1, 3, 1, 1, 1, 2, 1 };
    private const double GuardVariance = 0.3;
    private const int MaxSlots = 32; // indicator + 30 columns + indicator, with one to spare

    public static List<BarcodeResult> Read(BitImage image, bool tryHarder, bool all)
    {
        var results = new List<BarcodeResult>();
        var steps = tryHarder ? 12 : 6;
        var spacing = Math.Max(2.0, Math.Min(image.Width, image.Height) / (tryHarder ? 120.0 : 60.0));
        var groups = new List<Group>();
        for (var a = 0; a < steps; a++)
        {
            var angle = Math.PI * a / steps;
            Group? forward = null, backward = null;
            foreach (var line in ScanLine.Lines(image, angle, spacing))
            {
                FindGuards(line, ref forward);
                FindGuards(line.Reversed(), ref backward);
            }

            foreach (var g in new[] { forward, backward })
            {
                if (g is not null && (g.Starts.Count >= 3 || g.Stops.Count >= 3)) groups.Add(g);
            }
        }

        foreach (var group in groups.OrderByDescending(g => Math.Max(g.Starts.Count, g.Stops.Count)))
        {
            var result = DecodeGroup(image, group, spacing);
            if (result is null || results.Any(r => r.Text == result.Text)) continue;
            results.Add(result);
            if (!all) break;
        }

        return results;
    }

    private sealed class Group
    {
        public Group(Point step) => Step = step;

        public Point Step { get; }
        public List<(Point At, double Unit)> Starts { get; } = new();
        public List<(Point At, double Unit)> Stops { get; } = new();
    }

    private static void FindGuards(ScanLine line, ref Group? group)
    {
        var runs = line.Runs;
        for (var i = 1; i + 8 < line.Count; i += 2)
        {
            if (Runs.Variance(runs, i, StartPattern, 17) < GuardVariance)
            {
                var unit = Runs.Sum(runs, i, 8) / 17.0;
                if (runs[i - 1] >= unit)
                {
                    group ??= new Group(line.Step);
                    group.Starts.Add((line.At(line.Positions[i]), unit));
                }
            }
            else if (i + 9 < line.Count && Runs.Variance(runs, i, StopPattern, 18) < GuardVariance)
            {
                var unit = Runs.Sum(runs, i, 9) / 18.0;
                if (runs[i + 9] >= unit)
                {
                    group ??= new Group(line.Step);
                    group.Stops.Add((line.At(line.Positions[i + 9]), unit));
                }
            }
        }
    }

    /// <summary>One codeword read on a scan line, counted in slots from the start or the stop pattern.</summary>
    private readonly struct CodewordRead
    {
        public CodewordRead(int slot, int cluster, int value)
        {
            Slot = slot;
            Cluster = cluster;
            Value = value;
        }

        public int Slot { get; }
        public int Cluster { get; }
        public int Value { get; }
    }

    private sealed class Votes
    {
        public readonly Dictionary<int, int> RowsHigh = new(), RowsLowAndLevel = new(), Columns = new();
        public readonly Dictionary<(int Row, int Slot, bool Forward), Dictionary<int, int>> Cells = new();
        public readonly List<(Point Start, Point End, int Row)> Extents = new();

        public static void Add(Dictionary<int, int> votes, int key) => votes[key] = votes.TryGetValue(key, out var n) ? n + 1 : 1;

        public static int Best(Dictionary<int, int> votes) => votes.Count == 0 ? -1 : votes.OrderByDescending(v => v.Value).First().Key;
    }

    private static BarcodeResult? DecodeGroup(BitImage image, Group group, double coarseSpacing)
    {
        var hits = group.Starts.Count >= 3 ? group.Starts : group.Stops;
        var fitted = FitLine(hits);
        if (fitted is null) return null;
        var (direction, kept, unit) = fitted.Value;

        // Rows run across the guard bars, in the reading direction of the lines that found them.
        var rowDirection = new Point(direction.Y, -direction.X);
        if (Point.Dot(rowDirection, group.Step) < 0) rowDirection = rowDirection * -1;
        var angle = Math.Atan2(rowDirection.Y, rowDirection.X);
        var offsets = kept.Select(p => ScanLine.OffsetOf(image, angle, p)).ToList();
        var margin = coarseSpacing + 4 * unit;
        var from = offsets.Min() - margin;
        var to = offsets.Max() + margin;
        var spacing = Math.Max(0.75, Math.Min(2.5, unit / 2));

        var votes = new Votes();
        var positions = new List<double>();
        for (var o = from; o <= to; o += spacing) positions.Add(o);
        foreach (var line in ScanLine.Lines(image, angle, positions)) ReadLine(line, votes);

        return Assemble(votes, rowDirection);
    }

    /// <summary>The direction of the guard bars, fitted through the points where they were found, ignoring outliers.</summary>
    private static (Point Direction, List<Point> Kept, double Unit)? FitLine(List<(Point At, double Unit)> hits)
    {
        var units = hits.Select(h => h.Unit).OrderBy(u => u).ToList();
        var unit = units[units.Count / 2];
        var points = hits.Where(h => h.Unit > unit * 0.6 && h.Unit < unit * 1.6).Select(h => h.At).ToList();
        Point direction = default;
        for (var pass = 0; pass < 3; pass++)
        {
            if (points.Count < 3) return null;
            var mean = new Point(points.Average(p => p.X), points.Average(p => p.Y));
            double sxx = 0, syy = 0, sxy = 0;
            foreach (var p in points)
            {
                var d = p - mean;
                sxx += d.X * d.X;
                syy += d.Y * d.Y;
                sxy += d.X * d.Y;
            }

            var theta = 0.5 * Math.Atan2(2 * sxy, sxx - syy);
            direction = new Point(Math.Cos(theta), Math.Sin(theta));
            var normal = new Point(-direction.Y, direction.X);
            var residuals = points.Select(p => Math.Abs(Point.Dot(p - mean, normal))).ToList();
            var limit = Math.Max(3 * unit, 3);
            var next = points.Where((_, i) => residuals[i] <= limit).ToList();
            if (next.Count == points.Count) break;
            points = next;
        }

        return points.Count < 3 ? null : (direction, points, unit);
    }

    private static void ReadLine(ScanLine line, Votes votes)
    {
        var runs = line.Runs;
        var startDone = false;
        var stopDone = false;
        for (var i = 1; i + 8 < line.Count && !(startDone && stopDone); i += 2)
        {
            if (!startDone && Runs.Variance(runs, i, StartPattern, 17) < GuardVariance)
            {
                startDone = true;
                var unit = Runs.Sum(runs, i, 8) / 17.0;
                var reads = Forward(line, i + 8, unit, out var end);
                Record(votes, reads, forward: true, line.At(line.Positions[i]), line.At(end));
                i += 6;
            }
            else if (!stopDone && i + 9 < line.Count && Runs.Variance(runs, i, StopPattern, 18) < GuardVariance)
            {
                stopDone = true;
                var unit = Runs.Sum(runs, i, 9) / 18.0;
                var reads = Backward(line, i, unit, out var start);
                Record(votes, reads, forward: false, line.At(start), line.At(line.Positions[i + 9]));
            }
        }
    }

    /// <summary>Reads codewords from the bar at run <paramref name="index"/> towards the stop pattern.</summary>
    private static List<CodewordRead> Forward(ScanLine line, int index, double unit, out double end)
    {
        var reads = new List<CodewordRead>();
        double x = line.Positions[index];
        end = x;
        for (var slot = 0; slot < MaxSlots && x < line.Length; slot++)
        {
            var j = NearestBar(line, x, unit);
            if (j < 0 || j + 8 > line.Count)
            {
                x += 17 * unit;
                continue;
            }

            if (j + 9 < line.Count && Runs.Variance(line.Runs, j, StopPattern, 18) < GuardVariance) break;
            var width = line.Positions[j + 8] - line.Positions[j];
            if (Math.Abs(width - 17 * unit) < 4 * unit && Pdf417Patterns.TryDecode(line.Runs, j, out var cluster, out var value))
            {
                reads.Add(new CodewordRead(slot, cluster, value));
                unit = 0.8 * unit + 0.2 * width / 17;
                x = line.Positions[j + 8];
                end = x;
            }
            else
            {
                x = line.Positions[j] + 17 * unit;
            }
        }

        return reads;
    }

    /// <summary>Reads codewords from the stop pattern at run <paramref name="stop"/> back towards the start pattern.</summary>
    private static List<CodewordRead> Backward(ScanLine line, int stop, double unit, out double start)
    {
        var reads = new List<CodewordRead>();
        double x = line.Positions[stop];
        start = x;
        for (var slot = 0; slot < MaxSlots && x - 17 * unit > 0; slot++)
        {
            var j = NearestBar(line, x - 17 * unit, unit);
            if (j < 0 || j + 8 > line.Count)
            {
                x -= 17 * unit;
                continue;
            }

            if (Runs.Variance(line.Runs, j, StartPattern, 17) < GuardVariance) break;
            var width = line.Positions[j + 8] - line.Positions[j];
            if (Math.Abs(line.Positions[j + 8] - x) < 3 * unit && Math.Abs(width - 17 * unit) < 4 * unit &&
                Pdf417Patterns.TryDecode(line.Runs, j, out var cluster, out var value))
            {
                reads.Add(new CodewordRead(slot, cluster, value));
                unit = 0.8 * unit + 0.2 * width / 17;
                x = line.Positions[j];
                start = x;
            }
            else
            {
                x = line.Positions[j + 8 <= line.Count ? j + 8 : j] - 17 * unit;
            }
        }

        return reads;
    }

    /// <summary>The bar (odd run) that starts nearest <paramref name="x"/>, or -1 if none is within a few modules.</summary>
    private static int NearestBar(ScanLine line, double x, double unit)
    {
        var positions = line.Positions;
        int lo = 0, hi = line.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (positions[mid] < x) lo = mid + 1;
            else hi = mid;
        }

        var best = -1;
        var bestDistance = 2.5 * unit;
        for (var k = Math.Max(1, lo - 3); k <= Math.Min(line.Count - 1, lo + 3); k++)
        {
            if (k % 2 == 0) continue;
            var d = Math.Abs(positions[k] - x);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = k;
            }
        }

        return best;
    }

    /// <summary>
    /// Votes for the row indicator metadata and the line's codewords. The indicator (slot 0)
    /// gives the row; each later codeword's cluster says whether the line has moved up or down a row.
    /// </summary>
    private static void Record(Votes votes, List<CodewordRead> reads, bool forward, Point start, Point end)
    {
        if (reads.Count == 0 || reads[0].Slot != 0) return;
        var indicator = reads[0];
        var row = indicator.Value / 30 * 3 + indicator.Cluster;
        var info = indicator.Value % 30;

        // Left indicator: clusters 0, 3, 6 hold rows/3, level and rows%3, columns. The right one is rotated by one.
        var kind = forward ? indicator.Cluster : (indicator.Cluster + 2) % 3;
        switch (kind)
        {
            case 0: Votes.Add(votes.RowsHigh, info); break;
            case 1: Votes.Add(votes.RowsLowAndLevel, info); break;
            default: Votes.Add(votes.Columns, info); break;
        }

        votes.Extents.Add((start, end, row));
        var current = row;
        foreach (var read in reads)
        {
            if (read.Slot != 0)
            {
                var step = ((read.Cluster - current % 3) % 3 + 3) % 3;
                current += step == 2 ? -1 : step;
            }

            if (current < 0) return;
            var key = (current, read.Slot, forward);
            if (!votes.Cells.TryGetValue(key, out var cell)) votes.Cells[key] = cell = new Dictionary<int, int>();
            Votes.Add(cell, read.Value);
        }
    }

    private static BarcodeResult? Assemble(Votes votes, Point rowDirection)
    {
        int rowsHigh = Votes.Best(votes.RowsHigh), rowsLow = Votes.Best(votes.RowsLowAndLevel), columns = Votes.Best(votes.Columns);
        if (rowsHigh < 0 || rowsLow < 0 || columns < 0) return null;
        var rows = rowsHigh * 3 + rowsLow % 3 + 1;
        var cols = columns + 1;
        var level = rowsLow / 3;
        if (rows < 3 || rows > 90 || level > 8) return null;
        var total = rows * cols;
        var checkWords = 1 << (level + 1);
        if (total > 928 || checkWords >= total) return null;

        // Merge the votes from both directions into the codeword matrix.
        var cells = new Dictionary<int, Dictionary<int, int>>();
        foreach (var entry in votes.Cells)
        {
            var (row, slot, forward) = entry.Key;
            if (row >= rows || slot < 1 || slot > cols) continue;
            var col = forward ? slot - 1 : cols - slot;
            var index = row * cols + col;
            if (!cells.TryGetValue(index, out var merged)) cells[index] = merged = new Dictionary<int, int>();
            foreach (var v in entry.Value) merged[v.Key] = (merged.TryGetValue(v.Key, out var n) ? n : 0) + v.Value;
        }

        var codewords = new int[total];
        var erasures = new List<int>();
        for (var i = 0; i < total; i++)
        {
            if (cells.TryGetValue(i, out var cell)) codewords[i] = Votes.Best(cell);
            else erasures.Add(i);
        }

        var corrected = Pdf417ErrorCorrection.Decode(codewords, checkWords, erasures);
        if (corrected < 0) return null;
        var length = codewords[0];
        if (length < 1 || length > total - checkWords) return null;
        var decoded = Pdf417HighLevelDecoder.Decode(new ArraySegment<int>(codewords, 1, length - 1));
        if (decoded is null) return null;

        return new BarcodeResult(BarcodeType.Pdf417, decoded.Text, decoded.Bytes, decoded.SawEci ? "]L1" : "]L2", Corners(votes, rows, rowDirection))
        {
            ErrorsCorrected = corrected,
        };
    }

    /// <summary>The symbol's corners, clockwise from its top-left, from the ends of the lines that read rows.</summary>
    private static List<BarcodePoint> Corners(Votes votes, int rows, Point rowDirection)
    {
        var across = new Point(-rowDirection.Y, rowDirection.X);
        double minAlong = double.MaxValue, maxAlong = double.MinValue, minAcross = double.MaxValue, maxAcross = double.MinValue;
        foreach (var (start, end, row) in votes.Extents)
        {
            if (row >= rows) continue;
            foreach (var p in new[] { start, end })
            {
                minAlong = Math.Min(minAlong, Point.Dot(p, rowDirection));
                maxAlong = Math.Max(maxAlong, Point.Dot(p, rowDirection));
                minAcross = Math.Min(minAcross, Point.Dot(p, across));
                maxAcross = Math.Max(maxAcross, Point.Dot(p, across));
            }
        }

        Point Corner(double along, double a) => rowDirection * along + across * a;
        return new[] { Corner(minAlong, minAcross), Corner(maxAlong, minAcross), Corner(maxAlong, maxAcross), Corner(minAlong, maxAcross) }
            .Select(p => new BarcodePoint((float)p.X, (float)p.Y))
            .ToList();
    }
}
