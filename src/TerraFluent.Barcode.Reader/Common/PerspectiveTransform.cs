namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// A plane projective transform (homography), built from four point pairs as the
/// composition of quadrilateral-to-square and square-to-quadrilateral maps.
/// </summary>
internal sealed class PerspectiveTransform
{
    // Row-major 3x3 matrix M with [x' y' w'] = M [x y 1].
    private readonly double[] _m;

    private PerspectiveTransform(double[] m) => _m = m;

    /// <summary>Maps source corners 0-3 to destination corners 0-3.</summary>
    public static PerspectiveTransform QuadrilateralToQuadrilateral(
        double sx0, double sy0, double sx1, double sy1, double sx2, double sy2, double sx3, double sy3,
        double dx0, double dy0, double dx1, double dy1, double dx2, double dy2, double dx3, double dy3)
    {
        var toSquare = Adjugate(SquareToQuadrilateral(sx0, sy0, sx1, sy1, sx2, sy2, sx3, sy3));
        return new PerspectiveTransform(Multiply(SquareToQuadrilateral(dx0, dy0, dx1, dy1, dx2, dy2, dx3, dy3), toSquare));
    }

    /// <summary>
    /// The affine map that best takes the <paramref name="from"/> points to the <paramref name="to"/>
    /// points, by least squares; <c>null</c> if the points do not span the plane.
    /// </summary>
    public static PerspectiveTransform? FitAffine(IReadOnlyList<Geometry.Point> from, IReadOnlyList<Geometry.Point> to)
    {
        var n = from.Count;
        if (n < 3) return null;
        var a = new double[3, 3];
        var bx = new double[3];
        var by = new double[3];
        for (var i = 0; i < n; i++)
        {
            var row = new[] { from[i].X, from[i].Y, 1.0 };
            for (var r = 0; r < 3; r++)
            {
                for (var c = 0; c < 3; c++) a[r, c] += row[r] * row[c];
                bx[r] += row[r] * to[i].X;
                by[r] += row[r] * to[i].Y;
            }
        }

        var px = Solve((double[,])a.Clone(), bx);
        var py = Solve(a, by);
        if (px is null || py is null) return null;
        return new PerspectiveTransform(new[] { px[0], px[1], px[2], py[0], py[1], py[2], 0, 0, 1.0 });
    }

    /// <summary>
    /// The homography that best takes the <paramref name="from"/> points to the <paramref name="to"/>
    /// points (least squares on the linearised equations, in normalised coordinates); <c>null</c> if
    /// there are fewer than five points or they are degenerate.
    /// </summary>
    public static PerspectiveTransform? FitHomography(IReadOnlyList<Geometry.Point> from, IReadOnlyList<Geometry.Point> to)
    {
        var n = from.Count;
        if (n < 5) return null;
        var (fromNorm, fromScale) = Normalise(from);
        var (toNorm, toScale) = Normalise(to);
        var a = new double[8, 8];
        var b = new double[8];
        var rows = new double[2][];
        for (var i = 0; i < n; i++)
        {
            var (x, y) = fromNorm(from[i]);
            var (u, v) = toNorm(to[i]);
            rows[0] = new[] { x, y, 1, 0, 0, 0, -x * u, -y * u };
            rows[1] = new[] { 0, 0, 0, x, y, 1, -x * v, -y * v };
            var rhs = new[] { u, v };
            for (var k = 0; k < 2; k++)
            {
                for (var r = 0; r < 8; r++)
                {
                    for (var c = 0; c < 8; c++) a[r, c] += rows[k][r] * rows[k][c];
                    b[r] += rows[k][r] * rhs[k];
                }
            }
        }

        var h = Solve(a, b);
        if (h is null) return null;
        var normalised = new[] { h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7], 1.0 };

        // Undo the normalisations: M = S_to^-1 * H * S_from.
        var sFrom = fromScale;
        var sToInverse = new[] { 1 / toScale[0], 0, toScale[2], 0, 1 / toScale[0], toScale[3], 0, 0, 1.0 };
        var m = Multiply(sToInverse, Multiply(normalised, new[] { sFrom[0], 0, sFrom[0] * -sFrom[2], 0, sFrom[0], sFrom[0] * -sFrom[3], 0, 0, 1.0 }));
        return new PerspectiveTransform(m);
    }

    /// <summary>A map moving the points' centroid to the origin and scaling their mean distance to 1; scale = [k, 0, cx, cy].</summary>
    private static (Func<Geometry.Point, (double, double)> Map, double[] Scale) Normalise(IReadOnlyList<Geometry.Point> points)
    {
        double cx = 0, cy = 0;
        foreach (var p in points)
        {
            cx += p.X;
            cy += p.Y;
        }

        cx /= points.Count;
        cy /= points.Count;
        double mean = 0;
        foreach (var p in points) mean += Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        mean /= points.Count;
        var k = mean > 1e-9 ? 1 / mean : 1;
        return (p => ((p.X - cx) * k, (p.Y - cy) * k), new[] { k, 0, cx, cy });
    }

    /// <summary>Solves A x = b by Gaussian elimination with partial pivoting; <c>null</c> if A is singular.</summary>
    private static double[]? Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++)
            {
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            }

            if (Math.Abs(a[pivot, col]) < 1e-12) return null;
            if (pivot != col)
            {
                for (var c = 0; c < n; c++) (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
                (b[col], b[pivot]) = (b[pivot], b[col]);
            }

            for (var r = col + 1; r < n; r++)
            {
                var f = a[r, col] / a[col, col];
                if (f == 0) continue;
                for (var c = col; c < n; c++) a[r, c] -= f * a[col, c];
                b[r] -= f * b[col];
            }
        }

        var x = new double[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var sum = b[r];
            for (var c = r + 1; c < n; c++) sum -= a[r, c] * x[c];
            x[r] = sum / a[r, r];
        }

        return x;
    }

    public (double X, double Y) Transform(double x, double y)
    {
        var m = _m;
        var w = m[6] * x + m[7] * y + m[8];
        return ((m[0] * x + m[1] * y + m[2]) / w, (m[3] * x + m[4] * y + m[5]) / w);
    }

    /// <summary>The map taking the unit square (0,0), (1,0), (1,1), (0,1) to corners 0, 1, 2, 3.</summary>
    private static double[] SquareToQuadrilateral(double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var sx = x0 - x1 + x2 - x3;
        var sy = y0 - y1 + y2 - y3;
        if (Math.Abs(sx) < 1e-9 && Math.Abs(sy) < 1e-9)
        {
            // The corners form a parallelogram: an affine map.
            return new[] { x1 - x0, x3 - x0, x0, y1 - y0, y3 - y0, y0, 0, 0, 1.0 };
        }

        double dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2;
        var denominator = dx1 * dy2 - dx2 * dy1;
        var g = (sx * dy2 - dx2 * sy) / denominator;
        var h = (dx1 * sy - sx * dy1) / denominator;
        return new[]
        {
            x1 - x0 + g * x1, x3 - x0 + h * x3, x0,
            y1 - y0 + g * y1, y3 - y0 + h * y3, y0,
            g, h, 1.0,
        };
    }

    private static double[] Adjugate(double[] m) => new[]
    {
        m[4] * m[8] - m[5] * m[7], m[2] * m[7] - m[1] * m[8], m[1] * m[5] - m[2] * m[4],
        m[5] * m[6] - m[3] * m[8], m[0] * m[8] - m[2] * m[6], m[2] * m[3] - m[0] * m[5],
        m[3] * m[7] - m[4] * m[6], m[1] * m[6] - m[0] * m[7], m[0] * m[4] - m[1] * m[3],
    };

    private static double[] Multiply(double[] a, double[] b)
    {
        var r = new double[9];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
            }
        }

        return r;
    }
}
