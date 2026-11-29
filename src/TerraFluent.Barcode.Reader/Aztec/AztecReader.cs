using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Aztec;

/// <summary>
/// Finds Aztec codes at any rotation, mirrored or not. A line through the bullseye crosses
/// its concentric squares as 9 (compact) or 13 (full-range) runs of the same width, at any
/// angle. The light ring just inside the outermost dark ring is a closed region; straight
/// lines fitted to its outer edges give the bullseye's corners to a fraction of a pixel, and
/// so the module grid. The orientation marks and the mode message (layers and data word
/// count, protected by its own Reed-Solomon code) are read around the bullseye; full-range
/// symbols then refine the grid along the reference grid lines before the layers are read.
/// </summary>
internal static class AztecReader
{
    public static List<BarcodeResult> Read(BitImage image, bool tryHarder, bool all)
    {
        var results = new List<BarcodeResult>();
        var tried = new HashSet<(int, int, bool)>();
        var step = tryHarder ? 1 : Math.Max(1, Math.Min(image.Width, image.Height) / 200);
        foreach (var angle in tryHarder ? new[] { 0.0, Math.PI / 2 } : new[] { 0.0 })
        {
            foreach (var line in ScanLine.Lines(image, angle, step))
            {
                var runs = line.Runs;
                for (var i = 5; i + 4 < line.Count; i += 2)
                {
                    if (!Equal(runs, i - 4, 9)) continue;
                    foreach (var compact in Equal(runs, i - 6, 13, line.Count) ? new[] { false, true } : new[] { true })
                    {
                        var centre = line.At((line.Positions[i] + line.Positions[i + 1] - 1) / 2.0);
                        var unit = (line.Positions[i + 4] - line.Positions[i - 3]) / 7.0;
                        var rings = compact ? 4 : 6;

                        // Each attempt is remembered on a two-pixel grid, so neighbouring lines through the same bullseye skip it.
                        var key = ((int)Math.Floor(centre.X / 2), (int)Math.Floor(centre.Y / 2), compact);
                        if (!tried.Add(key) || Near(tried, key, unit)) continue;
                        if (!CrossCheck(image, centre, 0, 1, unit, rings) ||
                            !CrossCheck(image, centre, Math.Sqrt(0.5), Math.Sqrt(0.5), unit, rings) ||
                            !CrossCheck(image, centre, Math.Sqrt(0.5), -Math.Sqrt(0.5), unit, rings))
                        {
                            continue;
                        }

                        var k = compact ? 3 : 5;
                        var seed = line.At((line.Positions[i + k] + line.Positions[i + k + 1]) / 2.0);
                        var result = TryBullseye(image, seed, centre, compact);
                        if (result is null) continue;
                        if (results.Any(r => r.Text == result.Text)) continue;
                        results.Add(result);
                        if (!all) return results;
                    }
                }
            }
        }

        return results;
    }

    /// <summary>Whether an attempt was already made within about three quarters of a module of <paramref name="key"/>.</summary>
    private static bool Near(HashSet<(int, int, bool)> tried, (int X, int Y, bool Compact) key, double unit)
    {
        var reach = (int)Math.Ceiling(unit * 0.75 / 2);
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                if ((dx != 0 || dy != 0) && tried.Contains((key.X + dx, key.Y + dy, key.Compact))) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks the bullseye along another line through its centre: the centre run and the
    /// rings out to <paramref name="rings"/> - 1 all the same width (which may differ from the
    /// width along the first line when the symbol is turned), then the outermost dark ring.
    /// </summary>
    private static bool CrossCheck(BitImage image, Point centre, double dx, double dy, double unit, int rings)
    {
        if (image.Sample(centre.X, centre.Y) != true) return false;
        var limit = unit * (rings + 1) * 2.5;
        var widths = new List<double>(2 * rings + 1);
        var outer = new int[2];
        double centreRun = 0;
        for (var side = 0; side < 2; side++)
        {
            var sign = side == 0 ? 1 : -1;
            var dark = true;
            var run = 0;
            var ring = 0;
            for (var t = 1; t < limit && ring <= rings; t++)
            {
                var v = image.Sample(centre.X + sign * dx * t, centre.Y + sign * dy * t);
                if (v is null) return false;
                if (v == dark)
                {
                    run++;
                    continue;
                }

                if (ring == 0) centreRun += run + 0.5;
                else if (ring < rings) widths.Add(run);
                else outer[side] = run;
                ring++;
                dark = !dark;
                run = 1;
            }

            if (ring < rings) return false;
            if (ring == rings) outer[side] = run; // the outer ring ran to the limit
        }

        widths.Add(centreRun);
        var mean = widths.Average();
        if (mean < unit * 0.5 || mean > unit * 2) return false;
        if (widths.Any(w => w < mean * 0.5 || w > mean * 1.5 + 0.5)) return false;
        return outer[0] > mean * 0.5 && outer[1] > mean * 0.5;
    }

    /// <summary>
    /// Whether <paramref name="count"/> runs from <paramref name="from"/> (a bar) look like a bullseye:
    /// all the same width, except that the outermost dark rings may run into dark modules beyond them.
    /// </summary>
    private static bool Equal(int[] runs, int from, int count, int total = int.MaxValue)
    {
        if (from < 1 || from + count > Math.Min(total, runs.Length)) return false;
        var sum = 0;
        for (var j = 1; j < count - 1; j++) sum += runs[from + j];
        var mean = (double)sum / (count - 2);
        if (mean < 1) return false;
        for (var j = 1; j < count - 1; j++)
        {
            var r = runs[from + j];
            if (r < mean * 0.5 || r > mean * 1.5 || Math.Abs(r - mean) > mean * 0.5 + 0.5) return false;
        }

        return runs[from] > mean * 0.5 && runs[from + count - 1] > mean * 0.5;
    }

    private static BarcodeResult? TryBullseye(BitImage image, Point seed, Point centre, bool compact)
    {
        var k = compact ? 3 : 5;
        var corners = RingCorners(image, seed, centre, k);
        if (corners is null) return null;

        // Module coordinates relative to the centre module; the ring's outer edge is at +-(k + 0.5).
        var e = k + 0.5;
        var transform = PerspectiveTransform.QuadrilateralToQuadrilateral(
            -e, -e, e, -e, e, e, -e, e,
            corners[0].X, corners[0].Y, corners[1].X, corners[1].Y, corners[2].X, corners[2].Y, corners[3].X, corners[3].Y);

        var ring = compact ? 5 : 7;
        foreach (var orientation in Orientations(image, transform, ring))
        {
            var mode = ModeMessage(image, transform, orientation, ring, compact);
            if (mode is null) continue;
            var (layers, dataWords) = mode.Value;
            var symbol = new Symbol(compact, layers, transform, orientation);
            if (!compact) symbol = Refine(image, symbol) ?? symbol;
            var result = Decode(image, symbol, dataWords);
            if (result is not null) return result;
        }

        return null;
    }

    /// <summary>One of the eight ways a symbol can lie: quarter turns, optionally mirrored.</summary>
    private readonly struct Orientation
    {
        public Orientation(int turns, bool mirrored)
        {
            Turns = turns;
            Mirrored = mirrored;
        }

        public int Turns { get; }
        public bool Mirrored { get; }

        /// <summary>Symbol module offsets from the centre to the offsets the image transform takes.</summary>
        public (double X, double Y) Apply(double x, double y)
        {
            if (Mirrored) x = -x;
            for (var t = 0; t < Turns; t++) (x, y) = (-y, x);
            return (x, y);
        }
    }

    private sealed class Symbol
    {
        public Symbol(bool compact, int layers, PerspectiveTransform transform, Orientation orientation)
        {
            Compact = compact;
            Layers = layers;
            Transform = transform;
            Orientation = orientation;
            BaseSize = (compact ? 11 : 14) + 4 * layers;
            Size = compact ? BaseSize : BaseSize + 1 + 2 * ((BaseSize / 2 - 1) / 15);
        }

        public bool Compact { get; }
        public int Layers { get; }
        public PerspectiveTransform Transform { get; }
        public Orientation Orientation { get; }
        public int BaseSize { get; }
        public int Size { get; }

        public Point ToImage(double dx, double dy)
        {
            var (x, y) = Orientation.Apply(dx, dy);
            var (ix, iy) = Transform.Transform(x, y);
            return new Point(ix, iy);
        }

        public bool Dark(BitImage image, double dx, double dy)
        {
            var p = ToImage(dx, dy);
            return image.Sample(p.X, p.Y) ?? false;
        }
    }

    /// <summary>
    /// Corners (clockwise on screen) of the light ring <paramref name="k"/> modules from the centre:
    /// lines fitted through the midpoints between its outermost light pixels and their dark neighbours.
    /// </summary>
    private static Point[]? RingCorners(BitImage image, Point seed, Point centre, int k)
    {
        int sx = (int)seed.X, sy = (int)seed.Y;
        if (sx < 0 || sy < 0 || sx >= image.Width || sy >= image.Height || image[sx, sy]) return null;
        var maxPixels = (int)Math.Min(4_000_000, Math.Pow((seed - centre).Length * 3, 2));
        var region = new HashSet<int>();
        var queue = new Queue<int>();
        var width = image.Width;
        region.Add(sy * width + sx);
        queue.Enqueue(sy * width + sx);
        var edges = new List<Point>();
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            int x = p % width, y = p / width;
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
            {
                if (nx < 0 || ny < 0 || nx >= width || ny >= image.Height) return null; // the region leaks to the edge
                var q = ny * width + nx;
                if (image[nx, ny])
                {
                    edges.Add(new Point((x + nx) / 2.0 + 0.5, (y + ny) / 2.0 + 0.5));
                    continue;
                }

                if (!region.Add(q)) continue;
                if (region.Count > maxPixels) return null;
                queue.Enqueue(q);
            }
        }

        // The region must surround the centre: a ring, not a blob beside it.
        var hullPoints = region.Select(p => new Point(p % width + 0.5, p / width + 0.5)).ToList();
        var hull = Geometry.ConvexHull(hullPoints);
        var rect = Geometry.MinimumAreaRectangle(hull);
        if (rect is null) return null;
        var rectCentre = (rect[0] + rect[1] + rect[2] + rect[3]) * 0.25;
        double sideA = (rect[1] - rect[0]).Length, sideB = (rect[2] - rect[1]).Length;
        if (Math.Max(sideA, sideB) > Math.Min(sideA, sideB) * 1.4) return null;
        if ((rectCentre - centre).Length > (sideA + sideB) / 2 / (2 * k + 1) * 1.5) return null;

        // Sort the outer edge points onto the rectangle's four sides.
        var u = (rect[1] - rect[0]) * (1 / sideA);
        var v = (rect[2] - rect[1]) * (1 / sideB);
        double halfU = sideA / 2, halfV = sideB / 2;
        var inner = ((k - 0.5) / (k + 0.5) + 1) / 2;
        var sides = new List<Point>[4];
        for (var s = 0; s < 4; s++) sides[s] = new List<Point>();
        foreach (var p in edges)
        {
            var d = p - rectCentre;
            double a = Point.Dot(d, u) / halfU, b = Point.Dot(d, v) / halfV;
            if (Math.Max(Math.Abs(a), Math.Abs(b)) < inner) continue; // the inner edge of the ring
            if (Math.Abs(a) > 0.85 && Math.Abs(b) > 0.85) continue;  // near a corner
            if (Math.Abs(b) >= Math.Abs(a)) sides[b < 0 ? 0 : 2].Add(p);
            else sides[a > 0 ? 1 : 3].Add(p);
        }

        var lines = new (Point Point, Point Direction)[4];
        for (var s = 0; s < 4; s++)
        {
            if (sides[s].Count < 4) return null;
            lines[s] = FitLine(sides[s]);
        }

        // Sides 0-3 are the -v, +u, +v, -u edges; consecutive intersections are the corners.
        var corners = new Point[4];
        for (var s = 0; s < 4; s++)
        {
            var c = Intersect(lines[(s + 3) % 4], lines[s]);
            if (c is null) return null;
            corners[s] = c.Value;
        }

        // Clockwise on screen (y down): TL, TR, BR, BL in some rotation.
        if (Point.Cross(corners[1] - corners[0], corners[2] - corners[1]) < 0) Array.Reverse(corners);
        return corners;
    }

    private static (Point Point, Point Direction) FitLine(List<Point> points)
    {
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
        return (mean, new Point(Math.Cos(theta), Math.Sin(theta)));
    }

    private static Point? Intersect((Point Point, Point Direction) a, (Point Point, Point Direction) b)
    {
        var denominator = Point.Cross(a.Direction, b.Direction);
        if (Math.Abs(denominator) < 1e-6) return null;
        var t = Point.Cross(b.Point - a.Point, b.Direction) / denominator;
        return a.Point + a.Direction * t;
    }

    /// <summary>The orientations whose orientation marks match best, best first.</summary>
    private static List<Orientation> Orientations(BitImage image, PerspectiveTransform transform, int r)
    {
        // Dark: three modules at the top-left corner, two at the top-right, one at the bottom-right. Light: the rest of each corner.
        var dark = new[] { (-r, -r), (-r + 1, -r), (-r, -r + 1), (r, -r), (r, -r + 1), (r, r - 1) };
        var light = new[] { (r - 1, -r), (r, r), (r - 1, r), (-r, r), (-r + 1, r), (-r, r - 1) };
        var scored = new List<(Orientation O, int Score)>();
        foreach (var mirrored in new[] { false, true })
        {
            for (var turns = 0; turns < 4; turns++)
            {
                var o = new Orientation(turns, mirrored);
                var symbol = new Symbol(true, 1, transform, o);
                var score = dark.Count(p => symbol.Dark(image, p.Item1, p.Item2)) + light.Count(p => !symbol.Dark(image, p.Item1, p.Item2));
                scored.Add((o, score));
            }
        }

        return scored.Where(s => s.Score >= 9).OrderByDescending(s => s.Score).Select(s => s.O).ToList();
    }

    /// <summary>The layer count and data word count, or <c>null</c> if the mode message does not decode.</summary>
    private static (int Layers, int DataWords)? ModeMessage(BitImage image, PerspectiveTransform transform, Orientation orientation, int r, bool compact)
    {
        var symbol = new Symbol(compact, 1, transform, orientation);
        var positions = new List<int>();
        for (var d = -r + 2; d <= r - 2; d++)
        {
            if (!compact && d == 0) continue;
            positions.Add(d);
        }

        var perSide = positions.Count;
        var bits = new bool[perSide * 4];
        for (var i = 0; i < perSide; i++)
        {
            var d = positions[i];
            bits[i] = symbol.Dark(image, d, -r);
            bits[perSide + i] = symbol.Dark(image, r, d);
            bits[2 * perSide + i] = symbol.Dark(image, -d, r);
            bits[3 * perSide + i] = symbol.Dark(image, -r, -d);
        }

        var nibbles = new int[bits.Length / 4];
        for (var i = 0; i < bits.Length; i++) nibbles[i / 4] = (nibbles[i / 4] << 1) | (bits[i] ? 1 : 0);
        var dataNibbles = compact ? 2 : 4;
        if (ReedSolomonDecoder.Decode(GaloisField.Aztec4, nibbles, nibbles.Length - dataNibbles) < 0) return null;
        if (compact)
        {
            var value = (nibbles[0] << 4) | nibbles[1];
            return ((value >> 6) + 1, (value & 0x3F) + 1);
        }

        var full = (nibbles[0] << 12) | (nibbles[1] << 8) | (nibbles[2] << 4) | nibbles[3];
        return ((full >> 11) + 1, (full & 0x7FF) + 1);
    }

    /// <summary>
    /// Re-fits the grid of a full-range symbol from the centre row and column of the reference
    /// grid: modules alternate dark and light along them all the way to the edge, so following
    /// them outwards finds the image position of each end without extrapolating from the bullseye.
    /// </summary>
    private static Symbol? Refine(BitImage image, Symbol symbol)
    {
        var half = symbol.Size / 2 & ~1; // the last dark module on each arm
        if (half <= 8) return null;
        var ends = new Point[4];
        var directions = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) };
        for (var a = 0; a < 4; a++)
        {
            var end = Follow(image, symbol, directions[a].Item1, directions[a].Item2, half);
            if (end is null) return null;
            ends[a] = end.Value;
        }

        // Map the four arm ends (in the symbol's own orientation) through a new transform.
        var mapped = new (double X, double Y)[4];
        for (var a = 0; a < 4; a++) mapped[a] = symbol.Orientation.Apply(directions[a].Item1 * half, directions[a].Item2 * half);
        var transform = PerspectiveTransform.QuadrilateralToQuadrilateral(
            mapped[0].X, mapped[0].Y, mapped[1].X, mapped[1].Y, mapped[2].X, mapped[2].Y, mapped[3].X, mapped[3].Y,
            ends[0].X, ends[0].Y, ends[1].X, ends[1].Y, ends[2].X, ends[2].Y, ends[3].X, ends[3].Y);
        return new Symbol(symbol.Compact, symbol.Layers, transform, symbol.Orientation);
    }

    /// <summary>
    /// Follows the alternating modules from the centre along (dx, dy) for <paramref name="count"/>
    /// modules, re-centring on each module along the line, and returns the image position of the last one.
    /// </summary>
    private static Point? Follow(BitImage image, Symbol symbol, int dx, int dy, int count)
    {
        var position = symbol.ToImage(0, 0);
        var step = symbol.ToImage(dx, dy) - position;
        var unit = step.Length;
        if (unit < 1) return null;
        var direction = step * (1 / unit);
        var start = 8; // past the bullseye and mode message, where the prediction is still good
        position = symbol.ToImage(dx * start, dy * start);
        step = symbol.ToImage(dx * (start + 1), dy * (start + 1)) - position;
        for (var m = start + 1; m <= count; m++)
        {
            var predicted = position + step;
            var dark = m % 2 == 0;

            // The run of the expected colour nearest the prediction, sampled a quarter pixel apart along the line.
            var reach = (int)Math.Ceiling(unit * 1.2 * 4);
            var samples = new bool[2 * reach + 1];
            for (var i = 0; i < samples.Length; i++)
            {
                var p = predicted + direction * ((i - reach) / 4.0);
                samples[i] = image.Sample(p.X, p.Y) == dark;
            }

            var hit = -1;
            for (var d = 0; d <= reach && hit < 0; d++)
            {
                if (samples[reach - d]) hit = reach - d;
                else if (samples[reach + d]) hit = reach + d;
            }

            if (hit < 0) return null;
            int first = hit, last = hit;
            while (first > 0 && samples[first - 1]) first--;
            while (last < samples.Length - 1 && samples[last + 1]) last++;
            if (first == 0 || last == samples.Length - 1) return null; // no edge in reach: not alternating modules
            var offset = ((first + last) / 2.0 - reach) / 4.0;
            var centre = predicted + direction * offset;
            var moved = centre - position;
            step = step * 0.7 + moved * 0.3;
            position = centre;
        }

        return position;
    }

    private static BarcodeResult? Decode(BitImage image, Symbol symbol, int dataWords)
    {
        var (compact, layers, baseSize, size) = (symbol.Compact, symbol.Layers, symbol.BaseSize, symbol.Size);
        var centre = size / 2;
        var map = new int[baseSize];
        for (int p = 0, k = 0; p < size; p++)
        {
            if (compact || Math.Abs(p - centre) % 16 != 0) map[k++] = p;
        }

        // Sample the whole symbol once.
        var grid = new bool[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++) grid[y * size + x] = symbol.Dark(image, x - centre, y - centre);
        }

        var capacityBits = ((compact ? 88 : 112) + 16 * layers) * layers;
        var stream = new bool[capacityBits];
        var bit = 0;
        for (var layer = 0; layer < layers; layer++)
        {
            var side = (layers - layer) * 4 + (compact ? 9 : 12);
            int near = 2 * layer, far = baseSize - 1 - 2 * layer;
            for (var s = 0; s < 4; s++)
            {
                for (var j = 0; j < side; j++)
                {
                    for (var depth = 0; depth < 2; depth++)
                    {
                        var (x, y) = s switch
                        {
                            0 => (near + depth, near + j),
                            1 => (near + j, far - depth),
                            2 => (far - depth, far - j),
                            _ => (far - j, near + depth),
                        };

                        stream[bit++] = grid[map[y] * size + map[x]];
                    }
                }
            }
        }

        var wordSize = layers switch
        {
            <= 2 => 6,
            <= 8 => 8,
            <= 22 => 10,
            _ => 12,
        };
        var field = wordSize switch
        {
            6 => GaloisField.Aztec6,
            8 => GaloisField.DataMatrix,
            10 => GaloisField.Aztec10,
            _ => GaloisField.Aztec12,
        };
        var totalWords = capacityBits / wordSize;
        if (dataWords >= totalWords) return null;
        var words = new int[totalWords];
        var position = capacityBits % wordSize;
        for (var w = 0; w < totalWords; w++)
        {
            var value = 0;
            for (var b = 0; b < wordSize; b++) value = (value << 1) | (stream[position++] ? 1 : 0);
            words[w] = value;
        }

        var corrected = ReedSolomonDecoder.Decode(field, words, totalWords - dataWords);
        if (corrected < 0) return null;

        // Remove the stuffed bits: a word whose first b - 1 bits are equal carries only those bits.
        var bits = new List<bool>(dataWords * wordSize);
        var allOnes = (1 << wordSize) - 1;
        for (var w = 0; w < dataWords; w++)
        {
            var word = words[w];
            if (word == 0 || word == allOnes) return null;
            var top = word >> 1;
            var count = top == 0 || top == allOnes >> 1 ? wordSize - 1 : wordSize;
            for (var b = wordSize - 1; b > wordSize - 1 - count; b--) bits.Add(((word >> b) & 1) != 0);
        }

        var parsed = AztecBitstreamParser.Parse(bits.ToArray());
        if (parsed is null) return null;

        var edge = size / 2 + 0.5;
        var corners = new[] { symbol.ToImage(-edge, -edge), symbol.ToImage(edge, -edge), symbol.ToImage(edge, edge), symbol.ToImage(-edge, edge) }
            .Select(p => new BarcodePoint((float)p.X, (float)p.Y))
            .ToList();
        return new BarcodeResult(BarcodeType.Aztec, parsed.Text, parsed.Bytes, parsed.SymbologyIdentifier, corners)
        {
            IsGs1 = parsed.IsGs1,
            ErrorsCorrected = corrected,
        };
    }
}
