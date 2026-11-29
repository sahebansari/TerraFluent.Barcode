using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.DataMatrix;

/// <summary>
/// Finds Data Matrix symbols at any rotation: the solid L-shaped finder is one connected
/// dark region whose minimum-area rectangle is the symbol's outline. The two solid sides
/// fix the orientation, the alternating timing sides give the size, and the grid is sampled
/// through that rectangle.
/// </summary>
internal static class DataMatrixReader
{
    public static List<BarcodeResult> Read(BitImage image, bool all)
    {
        var results = new List<BarcodeResult>();
        foreach (var region in Geometry.DarkRegions(image, 24))
        {
            if (Math.Min(region.Width, region.Height) < 7) continue;
            var hull = Geometry.ConvexHull(region.OutlinePoints());
            var rect = Geometry.MinimumAreaRectangle(hull);
            if (rect is null) continue;
            var result = TryRectangle(image, rect);
            if (result is null) continue;
            if (results.Any(r => r.Text == result.Text)) continue;
            results.Add(result);
            if (!all) break;
        }

        return results;
    }

    private static BarcodeResult? TryRectangle(BitImage image, Point[] rect)
    {
        // In perspective the outline is a quadrilateral, not a rectangle: fit its four edges.
        if (Refine(image, rect[0], rect[1], rect[2], rect[3]) is { } quad && TryQuadrilateral(image, quad) is { } result) return result;
        return TryQuadrilateral(image, rect);
    }

    private static BarcodeResult? TryQuadrilateral(BitImage image, Point[] r)
    {
        double a = (r[1] - r[0]).Length, b = (r[2] - r[1]).Length;
        if (Math.Min(a, b) < 7 || Math.Max(a, b) / Math.Min(a, b) > 4.6) return null;
        var centre = (r[0] + r[1] + r[2] + r[3]) * 0.25;

        var solid = new bool[4];
        var shortSide = Math.Min(a, b);
        var insets = new[] { 0.6, 1.2, 2.0, 3.0, shortSide / 40 }.Where(d => d < shortSide / 8).ToArray();
        for (var i = 0; i < 4; i++) solid[i] = insets.Max(d => DarkFraction(image, r[i], r[(i + 1) % 4], centre, d)) >= 0.88;

        for (var i = 0; i < 4; i++)
        {
            // Sides i and i+1 meet at corner i+1: the finder's corner, bottom-left of the symbol.
            if (!solid[i] || !solid[(i + 1) % 4]) continue;
            var bl = r[(i + 1) % 4];
            var armA = r[i];
            var armB = r[(i + 2) % 4];
            var far = r[(i + 3) % 4];

            // Bottom-left to bottom-right, then to top-left, turns anticlockwise on screen (y down).
            foreach (var mirrored in new[] { false, true })
            {
                var (br, tl) = Geometry.Point.Cross(armA - bl, armB - bl) < 0 ? (armA, armB) : (armB, armA);
                if (mirrored) (br, tl) = (tl, br);
                var result = TryOrientation(image, tl, far, br, bl);
                if (result is not null) return result;
            }
        }

        return null;
    }

    private static BarcodeResult? TryOrientation(BitImage image, Point tl, Point tr, Point br, Point bl)
    {
        // The timing sides give the size. The arm thickness approximates the module size, but
        // dark data modules next to the arm, or blur, can inflate it, so several insets are
        // tried and every size they suggest is decoded until one passes error correction.
        var module = Math.Max(1.0, Math.Min(Thickness(image, bl, br, tl), Thickness(image, bl, tl, br)));
        var tried = new HashSet<DataMatrixSymbol>();
        foreach (var inset in new[] { module / 2, module / 3, module / 4, module * 0.7, 1.0 })
        {
            var cols = 2 * DarkRuns(image, tl, tr, (bl - tl) * (1 / (bl - tl).Length) * inset);
            var rows = 2 * DarkRuns(image, tr, br, (tl - tr) * (1 / (tl - tr).Length) * inset);
            var symbol = DataMatrixSymbol.Find(rows, cols);
            if (symbol is null || !tried.Add(symbol)) continue;
            var result = TryDecode(image, tl, tr, br, bl, symbol);
            if (result is not null) return result;
        }

        return null;
    }

    private static BarcodeResult? TryDecode(BitImage image, Point tl, Point tr, Point br, Point bl, DataMatrixSymbol symbol)
    {
        int rows = symbol.Rows, cols = symbol.Cols;
        var transform = PerspectiveTransform.QuadrilateralToQuadrilateral(
            0, 0, cols, 0, cols, rows, 0, rows,
            tl.X, tl.Y, tr.X, tr.Y, br.X, br.Y, bl.X, bl.Y);
        var grid = new bool[rows * cols];
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < cols; x++)
            {
                var (px, py) = transform.Transform(x + 0.5, y + 0.5);
                grid[y * cols + x] = image.Sample(px, py) ?? false;
            }
        }

        var decoded = DataMatrixGridDecoder.Decode(grid, symbol);
        if (decoded is null) return null;
        var parsed = DataMatrixBitstreamParser.Parse(decoded.Value.Data);
        if (parsed is null) return null;

        var corners = new[] { tl, tr, br, bl }.Select(p => new BarcodePoint((float)p.X, (float)p.Y)).ToList();
        return new BarcodeResult(BarcodeType.DataMatrix, parsed.Text, parsed.Bytes, parsed.SymbologyIdentifier, corners)
        {
            IsGs1 = parsed.IsGs1,
            ErrorsCorrected = decoded.Value.Corrected,
        };
    }

    /// <summary>
    /// The symbol's corners (top left, top right, bottom right, bottom left) where its four edges
    /// meet. Each edge is a line through the first dark pixels met coming in from outside the
    /// rectangle; on the timing sides light modules let the walk in further, so only the
    /// outermost points are kept.
    /// </summary>
    internal static Point[]? Refine(BitImage image, Point tl, Point tr, Point br, Point bl)
    {
        var corners = new[] { tl, tr, br, bl };
        var centre = (tl + tr + br + bl) * 0.25;
        var shortSide = Math.Min((tr - tl).Length, (bl - tl).Length);
        var lines = new (Point Point, Point Direction)[4];
        for (var side = 0; side < 4; side++)
        {
            Point from = corners[side], to = corners[(side + 1) % 4];
            var mid = (from + to) * 0.5;
            var inward = centre - mid;
            var along = to - from;
            var normal = new Point(-along.Y, along.X) * (1 / along.Length);
            if (Point.Dot(normal, inward) < 0) normal *= -1;
            var points = new List<Point>();
            var samples = Math.Max(12, (int)(along.Length / 2));
            for (var i = 0; i <= samples; i++)
            {
                var start = from + along * (0.08 + 0.84 * i / samples) - normal * 2;
                for (var t = 0.0; t < shortSide * 0.3; t += 0.25)
                {
                    var q = start + normal * t;
                    if (image.Sample(q.X, q.Y) == true)
                    {
                        points.Add(q - normal * 0.125);
                        break;
                    }
                }
            }

            for (var pass = 0; pass < 3 && points.Count >= 4; pass++)
            {
                var (p, d) = Rings.FitLine(points);
                var outward = new Point(-d.Y, d.X);
                if (Point.Dot(outward, normal) > 0) outward *= -1;
                var outermost = points.Max(q => Point.Dot(q - p, outward));
                var keep = points.Where(q => Point.Dot(q - p, outward) > outermost - Math.Max(1, shortSide / 100)).ToList();
                if (keep.Count < 4) break;
                points = keep;
            }

            if (points.Count < 4) return null;
            lines[side] = Rings.FitLine(points);
        }

        var result = new Point[4];
        for (var i = 0; i < 4; i++)
        {
            var corner = Rings.Intersect(lines[(i + 3) % 4], lines[i]);
            if (corner is not { } c || double.IsNaN(c.X) || (c - corners[i]).Length > shortSide / 3) return null;
            result[i] = c;
        }

        return result;
    }

    /// <summary>Share of dark samples along a side, a little inside the rectangle.</summary>
    private static double DarkFraction(BitImage image, Point from, Point to, Point centre, double inset)
    {
        var mid = (from + to) * 0.5;
        var inward = centre - mid;
        inward *= inset / inward.Length;
        var length = (to - from).Length;
        var samples = Math.Max(8, (int)length);
        var dark = 0;
        for (var i = 0; i < samples; i++)
        {
            var t = 0.03 + 0.94 * i / (samples - 1);
            var p = from + (to - from) * t + inward;
            if (image.Sample(p.X, p.Y) == true) dark++;
        }

        return (double)dark / samples;
    }

    /// <summary>The thinnest the solid arm from <paramref name="origin"/> towards <paramref name="along"/> gets, measured towards <paramref name="across"/>.</summary>
    private static double Thickness(BitImage image, Point origin, Point along, Point across)
    {
        var inward = across - origin;
        var span = inward.Length;
        inward *= 1 / span;
        var best = double.MaxValue;
        for (var i = 1; i < 12; i++)
        {
            var start = origin + (along - origin) * (0.1 + 0.8 * i / 12);

            // The rectangle hugs the outermost pixels, so a rotated edge may start a little light.
            var depth = 0.0;
            while (depth < span / 8 && image.Sample((start + inward * (depth + 0.25)).X, (start + inward * (depth + 0.25)).Y) != true) depth += 0.25;
            var edge = depth;
            while (depth < span / 2)
            {
                var p = start + inward * (depth + 0.25);
                if (image.Sample(p.X, p.Y) != true) break;
                depth += 0.25;
            }

            depth -= edge;
            best = Math.Min(best, depth + 0.25);
        }

        return best;
    }

    /// <summary>Dark runs along a timing side, sampled half a module inside it.</summary>
    private static int DarkRuns(BitImage image, Point from, Point to, Point inset)
    {
        var length = (to - from).Length;
        var steps = Math.Max(16, (int)(length * 4));
        var runs = 0;
        var previous = false;
        for (var i = 0; i <= steps; i++)
        {
            var p = from + (to - from) * ((double)i / steps) + inset;
            var dark = image.Sample(p.X, p.Y) == true;
            if (dark && !previous) runs++;
            previous = dark;
        }

        return runs;
    }
}
