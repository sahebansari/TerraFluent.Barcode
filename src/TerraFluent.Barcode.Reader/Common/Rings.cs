using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// The square light ring inside a finder pattern or bullseye, found by flood fill, gives the
/// pattern's corners to a fraction of a pixel: straight lines are fitted to its outer edges.
/// </summary>
internal static class Rings
{
    /// <summary>
    /// Corners (clockwise on screen) of the light ring <paramref name="k"/> modules from the centre:
    /// lines fitted through the midpoints between its outermost light pixels and their dark neighbours.
    /// </summary>
    public static Point[]? LightRingCorners(BitImage image, Point seed, Point centre, int k)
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

    public static (Point Point, Point Direction) FitLine(List<Point> points)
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

    public static Point? Intersect((Point Point, Point Direction) a, (Point Point, Point Direction) b)
    {
        var denominator = Point.Cross(a.Direction, b.Direction);
        if (Math.Abs(denominator) < 1e-6) return null;
        var t = Point.Cross(b.Point - a.Point, b.Direction) / denominator;
        return a.Point + a.Direction * t;
    }
}
