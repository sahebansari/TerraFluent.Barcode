using System.Globalization;
using System.Numerics;
using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Postal;

/// <summary>
/// USPS Intelligent Mail barcode (USPS-B-3200). A scan line through the tracker band crosses
/// all 65 bars as evenly spaced dark runs; from each bar's centre the reader walks across
/// the line to find how far the bar reaches on either side, which sorts the bars into full
/// bars, ascenders, descenders and trackers. The bars give ten 13-bit characters, the
/// characters ten codewords and an 11-bit frame check sequence, and the codewords the
/// tracking and routing codes. Upside-down symbols are read too.
/// </summary>
internal static class IntelligentMailReader
{
    private const int Bars = 65;

    // Bar-to-character mapping, USPS-B-3200 Table 22: for each bar, the character and bit of its
    // descender, then of its ascender.
    private static readonly byte[] BarMap =
    {
        7, 2, 4, 3, 1, 10, 0, 0, 9, 12, 2, 8, 5, 5, 6, 11, 8, 9, 3, 1,
        0, 1, 5, 12, 2, 5, 1, 8, 4, 4, 9, 11, 6, 3, 8, 10, 3, 9, 7, 6,
        5, 11, 1, 4, 8, 5, 2, 12, 9, 10, 0, 2, 7, 1, 6, 7, 3, 6, 4, 9,
        0, 3, 8, 6, 6, 4, 2, 7, 1, 1, 9, 9, 7, 10, 5, 2, 4, 0, 3, 8,
        6, 2, 0, 4, 8, 11, 1, 0, 9, 8, 3, 12, 2, 6, 7, 7, 5, 1, 4, 10,
        1, 12, 6, 9, 7, 3, 8, 0, 5, 8, 9, 7, 4, 6, 2, 10, 3, 4, 0, 5,
        8, 4, 5, 7, 7, 11, 1, 9, 6, 0, 9, 6, 0, 6, 4, 8, 2, 1, 3, 2,
        5, 9, 8, 12, 4, 11, 6, 1, 9, 5, 7, 4, 3, 3, 1, 2, 0, 7, 2, 0,
        1, 3, 4, 1, 6, 10, 3, 5, 8, 7, 9, 4, 2, 11, 5, 6, 0, 8, 7, 12,
        4, 2, 8, 1, 5, 10, 3, 0, 9, 3, 0, 9, 6, 5, 2, 4, 7, 8, 1, 7,
        5, 0, 4, 5, 2, 3, 0, 10, 6, 12, 9, 2, 3, 11, 1, 6, 8, 8, 7, 9,
        5, 4, 0, 11, 1, 5, 2, 2, 9, 1, 4, 12, 8, 3, 6, 6, 7, 0, 3, 7,
        4, 7, 7, 5, 0, 12, 1, 11, 2, 9, 9, 0, 6, 8, 5, 3, 3, 10, 8, 2,
    };
    private static readonly Dictionary<int, int> FiveOfThirteen = Index(BuildTable(5, 1287));
    private static readonly Dictionary<int, int> TwoOfThirteen = Index(BuildTable(2, 78));

    public static List<BarcodeResult> Read(BitImage image, bool tryHarder, bool all)
    {
        var results = new List<BarcodeResult>();
        var seeds = new List<(ScanLine Line, int First, int Count)>();
        var angles = new List<double> { 0, Math.PI / 2 };
        angles.AddRange(Linear.BarOrientation.Angles(image, 4).Where(a => angles.All(b => Math.Abs(a - b) > 0.02)));
        foreach (var angle in angles)
        {
            var across = Math.Abs(Math.Cos(angle)) > 0.5 ? image.Height : image.Width;
            var spacing = tryHarder ? 1 : Math.Max(1, across / 240.0);
            foreach (var line in ScanLine.Lines(image, angle, spacing))
            {
                if (Collect(image, line, results, seeds, all)) return results;
            }
        }
        // A tilted symbol leaves the tracker band before its end: follow the centres of the bars
        // a line did cross, and scan again along the line they lie on.
        foreach (var (line, first, count) in seeds.OrderByDescending(s => s.Count).Take(tryHarder ? 40 : 12))
        {
            if (results.Count > 0 && results.Any(r => Near(r, line.At(line.Positions[first])))) continue;
            var (current, start, bars) = (line, first, count);
            for (var iteration = 0; iteration < 4 && bars < Bars; iteration++)
            {
                var refined = Refine(image, current, start, bars);
                if (refined is null) break;
                var found = new List<(ScanLine, int, int)>();
                if (Collect(image, refined, results, found, all)) return results;
                if (found.Count == 0) break;
                var longest = found.OrderByDescending(f => f.Item3).First();
                if (longest.Item3 <= bars && iteration > 0) break;
                (current, start, bars) = longest;
            }
        }
        if (results.Count == 0 || all) ReadComponents(image, results, all);
        return results;
    }

    /// <summary>A small dark region: where its flood fill started, its centroid, and the direction and lengths of its principal axes.</summary>
    private sealed class Blob
    {
        public Blob(int start, int count, double sx, double sy, double sxx, double syy, double sxy)
        {
            Start = start;
            Centre = new Point(sx / count, sy / count);
            var xx = sxx / count - Centre.X * Centre.X + 1 / 12.0;
            var yy = syy / count - Centre.Y * Centre.Y + 1 / 12.0;
            var xy = sxy / count - Centre.X * Centre.Y;
            var theta = 0.5 * Math.Atan2(2 * xy, xx - yy);
            Axis = new Point(Math.Cos(theta), Math.Sin(theta));
            var mean = (xx + yy) / 2;
            var spread = Math.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy);
            Length = Math.Sqrt(12 * (mean + spread));
            Width = Math.Sqrt(12 * Math.Max(0, mean - spread));
        }

        public int Start { get; }
        public Point Centre { get; }
        public Point Axis { get; }
        public double Length { get; }
        public double Width { get; }
    }

    /// <summary>
    /// Finds symbols at any angle from the bars themselves: each bar is its own small dark
    /// region, and 65 of them in a row, evenly spaced across their length, are a symbol.
    /// </summary>
    private static void ReadComponents(BitImage image, List<BarcodeResult> results, bool all)
    {
        int w = image.Width, h = image.Height;
        var maxPixels = Math.Max(16, w * h / 400);
        var labels = new bool[w * h];
        var blobs = new List<Blob>();
        var stack = new int[w * h];
        for (var start = 0; start < labels.Length; start++)
        {
            if (labels[start] || image.Bits[start] == 0) continue;
            var count = 0;
            double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
            var top = 0;
            labels[start] = true;
            stack[top++] = start;
            while (top > 0)
            {
                var p = stack[--top];
                int x = p % w, y = p / w;
                count++;
                double cx = x + 0.5, cy = y + 0.5;
                sx += cx;
                sy += cy;
                sxx += cx * cx;
                syy += cy * cy;
                sxy += cx * cy;
                if (x > 0 && !labels[p - 1] && image.Bits[p - 1] != 0) { labels[p - 1] = true; stack[top++] = p - 1; }
                if (x < w - 1 && !labels[p + 1] && image.Bits[p + 1] != 0) { labels[p + 1] = true; stack[top++] = p + 1; }
                if (y > 0 && !labels[p - w] && image.Bits[p - w] != 0) { labels[p - w] = true; stack[top++] = p - w; }
                if (y < h - 1 && !labels[p + w] && image.Bits[p + w] != 0) { labels[p + w] = true; stack[top++] = p + w; }
            }

            if (count >= 2 && count <= maxPixels) blobs.Add(new Blob(start, count, sx, sy, sxx, syy, sxy));
        }

        // Every bar is its own region, though a tracker may be only a few pixels.
        var bars = blobs;
        if (bars.Count < Bars) return;
        var cell = Math.Max(4, bars.Average(b => b.Length) * 2);
        var grid = new Dictionary<(int, int), List<Blob>>();
        foreach (var b in bars)
        {
            var key = ((int)(b.Centre.X / cell), (int)(b.Centre.Y / cell));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<Blob>();
            list.Add(b);
        }

        var used = new HashSet<Blob>();
        // Start from the tall bars (full bars, ascenders and descenders are 4 to 6 times as long as wide).
        foreach (var seed in bars.Where(b => b.Length >= 4 && b.Length >= b.Width * 2.5).OrderByDescending(b => b.Length))
        {
            if (used.Contains(seed)) continue;
            var chain = Chain(seed, grid, cell);
            if (chain is null) continue;
            foreach (var b in chain) used.Add(b);
            var result = DecodeChain(image, chain);
            if (result is null || results.Any(r => r.Text == result.Text)) continue;
            results.Add(result);
            if (!all) return;
        }
    }

    /// <summary>The 65 bars in a row through <paramref name="seed"/>, in order, or <c>null</c>.</summary>
    private static List<Blob>? Chain(Blob seed, Dictionary<(int, int), List<Blob>> grid, double cell)
    {
        var u = new Point(-seed.Axis.Y, seed.Axis.X); // across the bars
        IEnumerable<Blob> Around(Point p, double radius)
        {
            int x0 = (int)((p.X - radius) / cell), x1 = (int)((p.X + radius) / cell), y0 = (int)((p.Y - radius) / cell), y1 = (int)((p.Y + radius) / cell);
            for (var x = x0; x <= x1; x++)
            {
                for (var y = y0; y <= y1; y++)
                {
                    if (grid.TryGetValue((x, y), out var list)) foreach (var b in list) yield return b;
                }
            }
        }

        // The pitch: the nearest bar of about the same width along u.
        Blob? next = null;
        var pitch = double.MaxValue;
        foreach (var b in Around(seed.Centre, seed.Length))
        {
            if (b == seed) continue;
            var d = b.Centre - seed.Centre;
            var along = Math.Abs(Point.Dot(d, u));
            var across = Math.Abs(Point.Dot(d, seed.Axis));
            if (along < seed.Width * 1.2 || across > along * 1.2 || b.Width > seed.Width * 2 + 1 || seed.Width > b.Width * 2 + 1) continue;
            if (b.Length >= b.Width * 2.5 && Math.Abs(Point.Dot(b.Axis, seed.Axis)) < 0.94) continue;
            if (along < pitch)
            {
                pitch = along;
                next = b;
            }
        }

        if (next is null) return null;
        // Bar by bar each way, following the row as it bends and the bars as they lean (in perspective
        // the bars of a long symbol lean one way at one end and the other way at the other). Bars are
        // placed along the row where their axes cross it: their centres differ in height, and a
        // leaning bar's centre is off to one side by as much.
        var chain = new List<Blob> { seed };
        foreach (var sign in new[] { 1, -1 })
        {
            var last = seed;
            var axis = seed.Axis;
            while (chain.Count <= Bars)
            {
                // The row: the line through the last few bars' centres.
                var direction = u * sign;
                var rowPoint = seed.Centre;
                List<Blob>? recent = null;
                if (chain.Count >= 4)
                {
                    recent = (sign > 0 ? chain.Skip(Math.Max(0, chain.Count - 12)) : chain.Take(12)).ToList();
                    var (point, fitted) = Rings.FitLine(recent.Select(b => b.Centre).ToList());
                    direction = Point.Dot(fitted, u * sign) < 0 ? fitted * -1 : fitted;
                    rowPoint = point;
                }

                var normal = new Point(-direction.Y, direction.X);
                var barAxis = axis;
                Point OnRow(Blob b)
                {
                    var a = b.Length >= b.Width * 2.5 ? b.Axis : barAxis;
                    var denominator = Point.Dot(a, normal);
                    if (Math.Abs(denominator) < 0.3) return b.Centre;
                    return b.Centre - a * (Point.Dot(b.Centre - rowPoint, normal) / denominator);
                }

                // In perspective the pitch changes along the symbol, too.
                if (recent is not null) pitch = Math.Abs(Point.Dot(OnRow(recent[recent.Count - 1]) - OnRow(recent[0]), direction)) / (recent.Count - 1);

                var expected = OnRow(last) + direction * pitch;
                Blob? best = null;
                var bestError = double.MaxValue;
                foreach (var b in Around(expected, pitch * 1.6))
                {
                    var alongError = Math.Abs(Point.Dot(OnRow(b) - expected, direction));
                    var acrossError = Math.Abs(Point.Dot(b.Centre - expected, normal));
                    if (alongError > pitch * 0.35 || acrossError > pitch * 1.4) continue;
                    if (b.Width > seed.Width * 2 + 1 || seed.Width > b.Width * 2 + 1) continue; // about the same width
                    if (b.Length < pitch * 0.45 || b.Length > pitch * 3.6 || b.Width > pitch * 0.85) continue; // a tracker (about one pitch long) to a full bar (three)
                    if (b.Length >= b.Width * 2.5 && Math.Abs(Point.Dot(b.Axis, axis)) < 0.94) continue; // and parallel to the last long bar, where the bar is long enough to tell
                    if (alongError + acrossError * 0.3 < bestError)
                    {
                        bestError = alongError + acrossError * 0.3;
                        best = b;
                    }
                }

                if (best is null || chain.Contains(best)) break;
                if (sign > 0) chain.Add(best);
                else chain.Insert(0, best);
                last = best;
                if (best.Length >= best.Width * 2.5) axis = best.Axis;
            }
        }

        return chain.Count == Bars ? chain : null;
    }

    /// <summary>The pixels of the dark region containing <paramref name="start"/>.</summary>
    private static List<int> Pixels(BitImage image, int start)
    {
        var w = image.Width;
        var seen = new HashSet<int> { start };
        var stack = new Stack<int>();
        stack.Push(start);
        var pixels = new List<int>();
        while (stack.Count > 0)
        {
            var p = stack.Pop();
            pixels.Add(p);
            int x = p % w, y = p / w;
            foreach (var (q, ok) in new[] { (p - 1, x > 0), (p + 1, x < w - 1), (p - w, y > 0), (p + w, y < image.Height - 1) })
            {
                if (ok && image.Bits[q] != 0 && seen.Add(q)) stack.Push(q);
            }
        }

        return pixels;
    }

    private static BarcodeResult? DecodeChain(BitImage image, List<Blob> chain)
    {
        var (point, u) = Rings.FitLine(chain.Select(b => b.Centre).ToList());
        if (Point.Dot(chain[Bars - 1].Centre - chain[0].Centre, u) < 0) u = u * -1;
        var n = new Point(-u.Y, u.X);
        var tops = new double[Bars];
        var bottoms = new double[Bars];
        for (var i = 0; i < Bars; i++)
        {
            double min = double.MaxValue, max = double.MinValue;
            foreach (var p in Pixels(image, chain[i].Start))
            {
                var offset = Point.Dot(new Point(p % image.Width + 0.5, p / image.Width + 0.5) - point, n);
                min = Math.Min(min, offset);
                max = Math.Max(max, offset);
            }

            tops[i] = min - 0.5;
            bottoms[i] = max + 0.5;
        }

        Point OnLine(Blob b) => point + u * Point.Dot(b.Centre - point, u);
        return DecodeExtents(tops, bottoms, OnLine(chain[0]), OnLine(chain[Bars - 1]), n);
    }

    private static bool Near(BarcodeResult r, Point p)
    {
        double minX = r.Corners.Min(c => c.X), maxX = r.Corners.Max(c => c.X), minY = r.Corners.Min(c => c.Y), maxY = r.Corners.Max(c => c.Y);
        return p.X >= minX - 2 && p.X <= maxX + 2 && p.Y >= minY - 2 && p.Y <= maxY + 2;
    }

    /// <summary>Reads the symbols the line crosses, and notes runs of ten or more regular bars as seeds; true when done.</summary>
    private static bool Collect(BitImage image, ScanLine line, List<BarcodeResult> results, List<(ScanLine, int, int)> seeds, bool all)
    {
        var runs = line.Runs;
        for (var i = 1; i + 2 * 10 < line.Count; i += 2)
        {
            var pitch = runs[i] + runs[i + 1];
            if (pitch < 2) continue;
            var k = 1;
            while (k < Bars && i + 2 * k < line.Count && Math.Abs(runs[i + 2 * k] + runs[i + 2 * k - 1] - pitch) <= pitch * 0.4) k++;
            if (k < 10) continue;
            var end = i + 2 * k - 1;
            var quiet = runs[i - 1] >= pitch * 1.5 && (end >= line.Count || runs[end] >= pitch * 1.5);
            if (k == Bars && quiet)
            {
                var result = Decode(image, line, i, pitch);
                if (result is not null && results.All(r => r.Text != result.Text))
                {
                    results.Add(result);
                    if (!all) return true;
                }
            }
            else
            {
                seeds.Add((line, i, k));
            }

            i = end;
        }

        return false;
    }

    /// <summary>The line through the middles of <paramref name="count"/> bars from run <paramref name="first"/>, or <c>null</c>.</summary>
    private static ScanLine? Refine(BitImage image, ScanLine line, int first, int count)
    {
        var n = new Point(-line.Step.Y, line.Step.X);
        var middles = new List<Point>(count);
        var reach = (line.Runs[first] + line.Runs[first + 1]) * 6.0;
        for (var b = 0; b < count; b++)
        {
            var run = first + 2 * b;
            var width = line.Runs[run];
            var centre = line.At(line.Positions[run] + (width - 1) / 2.0);
            var half = line.Step * Math.Max(0.5, (width - 1) / 2.0);
            var top = Extent(image, centre, n * -1, half, reach);
            var bottom = Extent(image, centre, n, half, reach);
            middles.Add(centre + n * ((bottom - top) / 2));
        }

        var (point, direction) = Rings.FitLine(middles);
        if (Point.Dot(direction, line.Step) < 0) direction = direction * -1;
        var angle = Math.Atan2(direction.Y, direction.X);
        if (Math.Abs(angle - Math.Atan2(line.Step.Y, line.Step.X)) < 1e-4) return null;
        return ScanLine.Lines(image, angle, new[] { ScanLine.OffsetOf(image, angle, point) }).First();
    }

    private static BarcodeResult? Decode(BitImage image, ScanLine line, int first, int pitch)
    {
        var n = new Point(-line.Step.Y, line.Step.X);
        var reach = pitch * 6.0;
        var tops = new double[Bars];
        var bottoms = new double[Bars];
        var centres = new Point[Bars];
        for (var b = 0; b < Bars; b++)
        {
            var run = first + 2 * b;
            var width = line.Runs[run];
            centres[b] = line.At(line.Positions[run] + (width - 1) / 2.0);
            var half = line.Step * Math.Max(0.5, (width - 1) / 2.0);
            tops[b] = -Extent(image, centres[b], n * -1, half, reach);
            bottoms[b] = Extent(image, centres[b], n, half, reach);
        }

        return DecodeExtents(tops, bottoms, centres[0], centres[Bars - 1], n);
    }

    /// <summary>
    /// Decodes bars from how far each reaches either side of a line through the symbol
    /// (<paramref name="tops"/> negative, along <paramref name="n"/>), the line running from the
    /// first bar at <paramref name="start"/> to the last at <paramref name="end"/>.
    /// </summary>
    private static BarcodeResult? DecodeExtents(double[] tops, double[] bottoms, Point start, Point end, Point n)
    {
        // Two levels at each end: the tracker's edge and the ascender's (or descender's).
        var (ascenders, topSplit) = Split(tops, high: true);
        var (descenders, bottomSplit) = Split(bottoms, high: false);
        var height = bottoms.Max() - tops.Min();
        if (topSplit < height * 0.15 || bottomSplit < height * 0.15) return null;

        foreach (var upsideDown in new[] { false, true })
        {
            foreach (var reversed in new[] { false, true })
            {
                var d = new bool[Bars];
                var a = new bool[Bars];
                for (var b = 0; b < Bars; b++)
                {
                    var source = reversed ? Bars - 1 - b : b;
                    d[b] = upsideDown ? ascenders[source] : descenders[source];
                    a[b] = upsideDown ? descenders[source] : ascenders[source];
                }

                var text = DecodeBars(d, a);
                if (text is null) continue;
                var top = n * tops.Min();
                var bottom = n * bottoms.Max();
                var quad = new[] { start + top, end + top, end + bottom, start + bottom };
                var turn = upsideDown && reversed ? 2 : 0; // read turned half way round: the symbol's top left is the line's bottom right
                var corners = Enumerable.Range(0, 4).Select(i => quad[(i + turn) % 4]).Select(p => new BarcodePoint((float)p.X, (float)p.Y)).ToList();
                return new BarcodeResult(BarcodeType.IntelligentMail, text, System.Text.Encoding.ASCII.GetBytes(text), "]X0", corners);
            }
        }

        return null;
    }

    /// <summary>How far the bar reaches from <paramref name="centre"/> along <paramref name="direction"/>, in pixels.</summary>
    private static double Extent(BitImage image, Point centre, Point direction, Point half, double reach)
    {
        const double Step = 0.5;
        for (var s = Step; s <= reach; s += Step)
        {
            var p = centre + direction * s;
            if (!Dark(image, p) && !Dark(image, p + half) && !Dark(image, p - half)) return s - Step / 2;
        }

        return reach;
    }

    private static bool Dark(BitImage image, Point p) => image.Sample(p.X, p.Y) ?? false;

    /// <summary>Marks the values beyond the midpoint of their range (the larger ones, or the smaller when not <paramref name="high"/>), and gives the range.</summary>
    private static (bool[] Marked, double Range) Split(double[] values, bool high)
    {
        double min = values.Min(), max = values.Max();
        var mid = (min + max) / 2;
        var marked = values.Select(v => high ? v < mid : v > mid).ToArray();
        return (marked, max - min);
    }

    /// <summary>The tracking and routing digits the bars hold, or <c>null</c> if the characters or the check sequence are wrong.</summary>
    internal static string? DecodeBars(bool[] descenders, bool[] ascenders)
    {
        var characters = new int[10];
        for (var bar = 0; bar < Bars; bar++)
        {
            if (descenders[bar]) characters[BarMap[bar * 4]] |= 1 << BarMap[bar * 4 + 1];
            if (ascenders[bar]) characters[BarMap[bar * 4 + 2]] |= 1 << BarMap[bar * 4 + 3];
        }

        var codewords = new int[10];
        var fcs = 0;
        for (var i = 0; i < 10; i++)
        {
            var c = characters[i];
            var inverted = QrCode.QrTables.BitCount(c) is 8 or 11;
            if (inverted)
            {
                c = ~c & 0x1FFF;
                fcs |= 1 << i;
            }

            if (FiveOfThirteen.TryGetValue(c, out var five)) codewords[i] = five;
            else if (TwoOfThirteen.TryGetValue(c, out var two)) codewords[i] = 1287 + two;
            else return null;
        }

        if (codewords[9] % 2 != 0) return null;
        codewords[9] /= 2;
        if (codewords[0] >= 659)
        {
            codewords[0] -= 659;
            fcs |= 1 << 10;
        }

        if (codewords[0] > 658 || codewords[9] > 635) return null;
        for (var i = 1; i < 9; i++)
        {
            if (codewords[i] > 1364) return null;
        }

        var number = new BigInteger(codewords[0]);
        for (var i = 1; i < 9; i++) number = number * 1365 + codewords[i];
        number = number * 636 + codewords[9];

        var bytes = new byte[13];
        var big = number.ToByteArray();
        if (big.Length > 14 || (big.Length == 14 && big[13] != 0)) return null;
        for (var i = 0; i < 13 && i < big.Length; i++) bytes[12 - i] = big[i];
        if (Crc11(bytes) != fcs) return null;

        // The last 18 tracking digits, then the second digit (0-4) and the first, then the routing code.
        var tracking = new char[20];
        for (var i = 19; i >= 2; i--)
        {
            tracking[i] = (char)('0' + (int)(number % 10));
            number /= 10;
        }

        tracking[1] = (char)('0' + (int)(number % 5));
        number /= 5;
        tracking[0] = (char)('0' + (int)(number % 10));
        number /= 10;

        string routing;
        if (number.IsZero) routing = string.Empty;
        else if (number <= 100000) routing = (number - 1).ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
        else if (number <= 1000100000) routing = (number - 100001).ToString(CultureInfo.InvariantCulture).PadLeft(9, '0');
        else if (number <= 100001000100000) routing = (number - 1000100001).ToString(CultureInfo.InvariantCulture).PadLeft(11, '0');
        else return null;
        return new string(tracking) + routing;
    }

    /// <summary>The 11-bit frame check sequence over the 102 data bits (the two high bits of the first byte are unused).</summary>
    private static int Crc11(byte[] bytes)
    {
        const int polynomial = 0x0F35;
        var fcs = 0x07FF;
        var data = bytes[0] << 5;
        for (var bit = 2; bit < 8; bit++)
        {
            fcs = ((fcs ^ data) & 0x400) != 0 ? (fcs << 1) ^ polynomial : fcs << 1;
            fcs &= 0x7FF;
            data <<= 1;
        }

        for (var i = 1; i < 13; i++)
        {
            data = bytes[i] << 3;
            for (var bit = 0; bit < 8; bit++)
            {
                fcs = ((fcs ^ data) & 0x400) != 0 ? (fcs << 1) ^ polynomial : fcs << 1;
                fcs &= 0x7FF;
                data <<= 1;
            }
        }

        return fcs;
    }

    /// <summary>
    /// The 13-bit characters with <paramref name="ones"/> bits set: pairs of a pattern and its
    /// bit reversal fill the table from the front, symmetric patterns from the back.
    /// </summary>
    private static int[] BuildTable(int ones, int length)
    {
        var table = new int[length];
        int lower = 0, upper = length - 1;
        for (var count = 0; count < 8192; count++)
        {
            if (QrCode.QrTables.BitCount(count) != ones) continue;
            var reverse = 0;
            for (var i = 0; i < 13; i++) reverse |= (count >> i & 1) << (12 - i);
            if (reverse < count) continue;
            if (reverse == count)
            {
                table[upper--] = count;
            }
            else
            {
                table[lower++] = count;
                table[lower++] = reverse;
            }
        }

        return table;
    }

    private static Dictionary<int, int> Index(int[] table)
    {
        var index = new Dictionary<int, int>(table.Length);
        for (var i = 0; i < table.Length; i++) index[table[i]] = i;
        return index;
    }
}
