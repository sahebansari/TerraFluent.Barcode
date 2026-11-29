using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.Common;

/// <summary>Connected dark regions, convex hulls and minimum-area rectangles.</summary>
internal static class Geometry
{
    internal readonly struct Point
    {
        public Point(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }
        public double Y { get; }

        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
        public static Point operator *(Point a, double k) => new(a.X * k, a.Y * k);
        public double Length => Math.Sqrt(X * X + Y * Y);
        public static double Cross(Point a, Point b) => a.X * b.Y - a.Y * b.X;
        public static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y;
    }

    /// <summary>A dark region: its pixel count, bounding box and, for each row it covers, the leftmost and rightmost pixel.</summary>
    internal sealed class Region
    {
        public int Pixels;
        public int MinX = int.MaxValue, MinY = int.MaxValue, MaxX = -1, MaxY = -1;
        public readonly Dictionary<int, (int Left, int Right)> Rows = new();

        public int Width => MaxX - MinX + 1;
        public int Height => MaxY - MinY + 1;

        public void Add(int x, int y)
        {
            Pixels++;
            MinX = Math.Min(MinX, x);
            MaxX = Math.Max(MaxX, x);
            MinY = Math.Min(MinY, y);
            MaxY = Math.Max(MaxY, y);
            Rows[y] = Rows.TryGetValue(y, out var r) ? (Math.Min(r.Left, x), Math.Max(r.Right, x)) : (x, x);
        }

        /// <summary>The corners of the region's extreme pixels, enough to give the exact convex hull.</summary>
        public List<Point> OutlinePoints()
        {
            var points = new List<Point>(Rows.Count * 4);
            foreach (var row in Rows)
            {
                points.Add(new Point(row.Value.Left, row.Key));
                points.Add(new Point(row.Value.Left, row.Key + 1));
                points.Add(new Point(row.Value.Right + 1, row.Key));
                points.Add(new Point(row.Value.Right + 1, row.Key + 1));
            }

            return points;
        }
    }

    /// <summary>4-connected dark regions with at least <paramref name="minPixels"/> pixels.</summary>
    public static List<Region> DarkRegions(BitImage image, int minPixels, int maxRegions = 400)
    {
        int w = image.Width, h = image.Height;
        var labels = new int[w * h];
        var regions = new List<Region>();
        var stack = new Stack<int>();
        var next = 0;
        for (var start = 0; start < labels.Length; start++)
        {
            if (labels[start] != 0 || image.Bits[start] == 0) continue;
            next++;
            var region = new Region();
            stack.Push(start);
            labels[start] = next;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int x = p % w, y = p / w;
                region.Add(x, y);
                if (x > 0) Visit(p - 1);
                if (x < w - 1) Visit(p + 1);
                if (y > 0) Visit(p - w);
                if (y < h - 1) Visit(p + w);
            }

            if (region.Pixels >= minPixels) regions.Add(region);
        }

        return regions.OrderByDescending(r => r.Pixels).Take(maxRegions).ToList();

        void Visit(int q)
        {
            if (labels[q] != 0 || image.Bits[q] == 0) return;
            labels[q] = next;
            stack.Push(q);
        }
    }

    /// <summary>Convex hull, counter-clockwise in y-up terms (Andrew's monotone chain).</summary>
    public static List<Point> ConvexHull(List<Point> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return sorted;
        var hull = new List<Point>(sorted.Count * 2);
        foreach (var pass in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
        {
            var start = hull.Count;
            foreach (var p in pass)
            {
                while (hull.Count >= start + 2 && Point.Cross(hull[hull.Count - 1] - hull[hull.Count - 2], p - hull[hull.Count - 2]) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            hull.RemoveAt(hull.Count - 1);
        }

        return hull;
    }

    /// <summary>
    /// The minimum-area rectangle around a convex hull (rotating calipers: one side lies on a
    /// hull edge). Returns its corners in order around the rectangle.
    /// </summary>
    public static Point[]? MinimumAreaRectangle(List<Point> hull)
    {
        if (hull.Count < 3) return null;
        Point[]? best = null;
        var bestArea = double.MaxValue;
        for (var i = 0; i < hull.Count; i++)
        {
            var edge = hull[(i + 1) % hull.Count] - hull[i];
            var length = edge.Length;
            if (length < 1e-9) continue;
            var u = edge * (1 / length);
            var n = new Point(-u.Y, u.X);
            double minU = double.MaxValue, maxU = double.MinValue, minN = double.MaxValue, maxN = double.MinValue;
            foreach (var p in hull)
            {
                var a = p.X * u.X + p.Y * u.Y;
                var b = p.X * n.X + p.Y * n.Y;
                minU = Math.Min(minU, a);
                maxU = Math.Max(maxU, a);
                minN = Math.Min(minN, b);
                maxN = Math.Max(maxN, b);
            }

            var area = (maxU - minU) * (maxN - minN);
            if (area < bestArea - 1e-9)
            {
                bestArea = area;
                best = new[] { u * minU + n * minN, u * maxU + n * minN, u * maxU + n * maxN, u * minU + n * maxN };
            }
        }

        return best;
    }
}
