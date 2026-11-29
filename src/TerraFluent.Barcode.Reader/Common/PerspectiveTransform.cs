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
