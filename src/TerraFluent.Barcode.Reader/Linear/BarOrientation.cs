using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// Estimates the directions that cross the bars of linear barcodes in an image, so that scan
/// lines can be laid along them at any angle. The image is cut into tiles; in a tile full of
/// parallel bars the edge gradients all point one way (or the opposite way). The structure
/// tensor gives that direction roughly and says how strongly the tile agrees on it; summing the
/// Sobel gradients, each flipped onto the same side, then gives it to a fraction of a degree,
/// because the sum along a straight edge does not depend on how its pixels staircase.
/// </summary>
internal static class BarOrientation
{
    /// <summary>Up to <paramref name="max"/> scan angles in radians, in [0, π), strongest first.</summary>
    public static List<double> Angles(BitImage image, int max)
    {
        int w = image.Width, h = image.Height;
        var tile = Math.Max(16, Math.Min(64, Math.Min(w, h) / 12));
        var bits = image.Bits;
        var candidates = new List<(double Angle, double Weight)>();
        for (var ty = 1; ty + tile < h; ty += tile)
        {
            for (var tx = 1; tx + tile < w; tx += tile)
            {
                double jxx = 0, jyy = 0, jxy = 0;
                var edges = 0;
                for (var y = ty; y < ty + tile; y++)
                {
                    for (var x = tx; x < tx + tile; x++)
                    {
                        var (gx, gy) = Sobel(bits, w, x, y);
                        if (gx == 0 && gy == 0) continue;
                        edges++;
                        jxx += gx * gx;
                        jyy += gy * gy;
                        jxy += gx * gy;
                    }
                }

                // Bars: plenty of edge pixels, nearly all with the same gradient direction.
                if (edges < tile * 2) continue;
                var energy = jxx + jyy;
                var coherence = Math.Sqrt((jxx - jyy) * (jxx - jyy) + 4 * jxy * jxy) / energy;
                if (coherence < 0.75) continue;
                var rough = 0.5 * Math.Atan2(2 * jxy, jxx - jyy);
                double rx = Math.Cos(rough), ry = Math.Sin(rough);

                double sx = 0, sy = 0;
                for (var y = ty; y < ty + tile; y++)
                {
                    for (var x = tx; x < tx + tile; x++)
                    {
                        var (gx, gy) = Sobel(bits, w, x, y);
                        if (gx * rx + gy * ry < 0)
                        {
                            gx = -gx;
                            gy = -gy;
                        }

                        sx += gx;
                        sy += gy;
                    }
                }

                var angle = Math.Atan2(sy, sx);
                if (angle < 0) angle += Math.PI;
                if (angle >= Math.PI) angle -= Math.PI;
                candidates.Add((angle, edges * coherence));
            }
        }

        // Group the tiles' angles (within 3 degrees, wrapping at 180) and keep the heaviest groups.
        var result = new List<double>();
        var remaining = candidates.OrderByDescending(c => c.Weight).ToList();
        var limit = 3 * Math.PI / 180;
        while (remaining.Count > 0 && result.Count < max)
        {
            var seed = remaining[0].Angle;
            var group = remaining.Where(c => Distance(c.Angle, seed) < limit).ToList();
            if (group.Count < 2) break; // a single tile is not a barcode
            double cx = 0, cy = 0;
            foreach (var c in group)
            {
                // Average on the doubled angle so that 179 and 1 degrees agree.
                cx += c.Weight * Math.Cos(2 * c.Angle);
                cy += c.Weight * Math.Sin(2 * c.Angle);
            }

            var mean = 0.5 * Math.Atan2(cy, cx);
            if (mean < 0) mean += Math.PI;
            result.Add(mean);
            remaining = remaining.Where(c => Distance(c.Angle, seed) >= limit).ToList();
        }

        return result;
    }

    private static double Distance(double a, double b)
    {
        var d = Math.Abs(a - b) % Math.PI;
        return Math.Min(d, Math.PI - d);
    }

    private static (int X, int Y) Sobel(byte[] bits, int w, int x, int y)
    {
        var i = y * w + x;
        int a = bits[i - w - 1], b = bits[i - w], c = bits[i - w + 1];
        int d = bits[i - 1], f = bits[i + 1];
        int g = bits[i + w - 1], k = bits[i + w], l = bits[i + w + 1];
        return (c + 2 * f + l - a - 2 * d - g, g + 2 * k + l - a - 2 * b - c);
    }
}
