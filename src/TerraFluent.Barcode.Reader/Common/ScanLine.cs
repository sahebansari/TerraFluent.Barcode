using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// The light and dark runs along one straight line through a thresholded image, sampled
/// one pixel apart. Runs always start and end with a light run (possibly of length zero),
/// so bars are at odd indices.
/// </summary>
internal sealed class ScanLine
{
    private ScanLine(int[] runs, int count, int[] positions, Point origin, Point step, double offset)
    {
        Runs = runs;
        Count = count;
        Positions = positions;
        Origin = origin;
        Step = step;
        Offset = offset;
    }

    public int[] Runs { get; }

    public int Count { get; }

    /// <summary>Where run i starts, in samples from the start of the line; the extra last entry is the line length.</summary>
    public int[] Positions { get; }

    /// <summary>The image point of sample 0.</summary>
    public Point Origin { get; }

    /// <summary>The image distance between neighbouring samples: a unit vector along the line.</summary>
    public Point Step { get; }

    /// <summary>The line's distance from the image centre, across the scan direction.</summary>
    public double Offset { get; }

    public int Length => Positions[Count];

    /// <summary>The image point at a distance along the line.</summary>
    public Point At(double along) => Origin + Step * along;

    /// <summary>The same line read the other way.</summary>
    public ScanLine Reversed()
    {
        var runs = new int[Count];
        var positions = new int[Count + 1];
        var length = Length;
        for (var i = 0; i < Count; i++) runs[i] = Runs[Count - 1 - i];
        for (var i = 0; i <= Count; i++) positions[i] = length - Positions[Count - i];
        return new ScanLine(runs, Count, positions, At(length - 1), Step * -1, -Offset);
    }

    /// <summary>
    /// Parallel lines at <paramref name="angle"/> radians (0 reads left to right, π/2 top to
    /// bottom), <paramref name="spacing"/> pixels apart, from the middle of the image outwards.
    /// </summary>
    public static IEnumerable<ScanLine> Lines(BitImage image, double angle, double spacing)
    {
        var step = new Point(Math.Cos(angle), Math.Sin(angle));
        var normal = new Point(-step.Y, step.X);
        var half = (Math.Abs(image.Width * normal.X) + Math.Abs(image.Height * normal.Y)) / 2;
        yield return Line(image, step, normal, 0);
        for (var offset = spacing; offset < half; offset += spacing)
        {
            yield return Line(image, step, normal, -offset);
            yield return Line(image, step, normal, offset);
        }
    }

    /// <summary>Parallel lines at the given offsets across the scan direction.</summary>
    public static IEnumerable<ScanLine> Lines(BitImage image, double angle, IEnumerable<double> offsets)
    {
        var step = new Point(Math.Cos(angle), Math.Sin(angle));
        var normal = new Point(-step.Y, step.X);
        foreach (var offset in offsets) yield return Line(image, step, normal, offset);
    }

    /// <summary>The offset across the scan direction of an image point, as <see cref="Offset"/> measures it.</summary>
    public static double OffsetOf(BitImage image, double angle, Point p)
    {
        var normal = new Point(-Math.Sin(angle), Math.Cos(angle));
        var centre = new Point(image.Width / 2.0, image.Height / 2.0);
        return Point.Dot(p - centre, normal);
    }

    private static ScanLine Line(BitImage image, Point step, Point normal, double offset)
    {
        var centre = new Point(image.Width / 2.0, image.Height / 2.0) + normal * offset;

        // Clip centre + t * step to the image (slab method), keeping sample points inside.
        double t0 = double.NegativeInfinity, t1 = double.PositiveInfinity;
        Clip(centre.X, step.X, image.Width, ref t0, ref t1);
        Clip(centre.Y, step.Y, image.Height, ref t0, ref t1);
        var length = t1 > t0 ? (int)Math.Floor(t1 - t0 + 0.5) : 0;
        var origin = centre + step * t0;
        var axisX = Math.Abs(step.Y) < 1e-9;
        var axisY = Math.Abs(step.X) < 1e-9;

        var runs = new int[length + 3];
        var positions = new int[length + 4];
        var count = 0;
        var current = false;
        var run = 0;
        var bits = image.Bits;
        var width = image.Width;
        int fixedX = Math.Min(width - 1, Math.Max(0, (int)Math.Floor(origin.X))), fixedY = Math.Min(image.Height - 1, Math.Max(0, (int)Math.Floor(origin.Y)));
        var height = image.Height;
        var grey = image.Grey;
        var threshold = image.Threshold + 0.5;
        var greyInverted = image.GreyInverted;
        for (var p = 0; p < length; p++)
        {
            bool dark;
            if (axisX || axisY)
            {
                int x, y;
                if (axisX)
                {
                    x = (int)(origin.X + step.X * (p + 0.5));
                    y = fixedY;
                }
                else
                {
                    x = fixedX;
                    y = (int)(origin.Y + step.Y * (p + 0.5));
                }

                if ((uint)x >= (uint)width) x = x < 0 ? 0 : width - 1;
                if ((uint)y >= (uint)height) y = y < 0 ? 0 : height - 1;
                dark = bits[y * width + x] != 0;
            }
            else
            {
                // Bilinear between the four nearest pixel centres (of the luminance when there is one global
                // threshold, else of the bits), so that edges cross the line at sub-pixel positions instead of
                // jittering by a pixel along the staircase of the thresholded image.
                var fx = origin.X + step.X * (p + 0.5) - 0.5;
                var fy = origin.Y + step.Y * (p + 0.5) - 0.5;
                var ix = (int)Math.Floor(fx);
                var iy = (int)Math.Floor(fy);
                double tx = fx - ix, ty = fy - iy;
                int x0 = Clamp(ix, width), x1 = Clamp(ix + 1, width), y0 = Clamp(iy, height), y1 = Clamp(iy + 1, height);
                int a = y0 * width + x0, b = y0 * width + x1, c = y1 * width + x0, d = y1 * width + x1;
                if (grey is not null)
                {
                    var value = (grey[a] * (1 - tx) + grey[b] * tx) * (1 - ty) + (grey[c] * (1 - tx) + grey[d] * tx) * ty;
                    dark = (value <= threshold) != greyInverted;
                }
                else
                {
                    dark = (bits[a] * (1 - tx) + bits[b] * tx) * (1 - ty) + (bits[c] * (1 - tx) + bits[d] * tx) * ty >= 0.5;
                }
            }

            if (dark == current)
            {
                run++;
                continue;
            }

            runs[count++] = run;
            positions[count] = p;
            current = dark;
            run = 1;
        }

        runs[count++] = run;
        positions[count] = length;
        if (current)
        {
            runs[count++] = 0;
            positions[count] = length;
        }

        // Sample p covers origin + step * (p + 0.5); shift the origin so At(p) is that point.
        return new ScanLine(runs, count, positions, origin + step * 0.5, step, offset);
    }

    private static int Clamp(int v, int size) => v < 0 ? 0 : v >= size ? size - 1 : v;

    private static void Clip(double start, double direction, int size, ref double t0, ref double t1)
    {
        if (Math.Abs(direction) < 1e-9)
        {
            if (start < 0 || start >= size)
            {
                t0 = 0;
                t1 = 0;
            }

            return;
        }

        var a = (0 - start) / direction;
        var b = (size - 1e-6 - start) / direction;
        if (a > b) (a, b) = (b, a);
        t0 = Math.Max(t0, a);
        t1 = Math.Min(t1, b);
    }
}
