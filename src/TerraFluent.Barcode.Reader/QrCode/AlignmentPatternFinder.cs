using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Finds the centre of a QR alignment pattern (a dark module inside a light ring inside
/// a dark ring) near where the finder patterns predict it.
/// </summary>
internal static class AlignmentPatternFinder
{
    public static (double X, double Y)? Find(BitImage image, double expectedX, double expectedY, double module)
    {
        foreach (var reach in new[] { 4, 8, 14 })
        {
            var radius = (int)Math.Ceiling(reach * module);
            int x0 = Math.Max(0, (int)(expectedX - radius)), x1 = Math.Min(image.Width - 1, (int)(expectedX + radius));
            int y0 = Math.Max(0, (int)(expectedY - radius)), y1 = Math.Min(image.Height - 1, (int)(expectedY + radius));
            (double X, double Y)? best = null;
            var bestDistance = double.MaxValue;

            for (var y = y0; y <= y1; y++)
            {
                var x = x0;
                while (x <= x1)
                {
                    // The centre module: a dark run about one module wide.
                    if (!image[x, y])
                    {
                        x++;
                        continue;
                    }

                    var start = x;
                    while (x <= x1 && image[x, y]) x++;
                    var cx = (start + x - 1) / 2.0;
                    if (!IsCentre(image, (int)cx, y, module, vertical: false, out var refinedX)) continue;
                    if (!IsCentre(image, (int)refinedX, y, module, vertical: true, out var refinedY)) continue;
                    if (!IsCentre(image, (int)refinedX, (int)refinedY, module, vertical: false, out refinedX)) continue;
                    var d = (refinedX - expectedX) * (refinedX - expectedX) + (refinedY - expectedY) * (refinedY - expectedY);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = (refinedX, refinedY);
                    }
                }
            }

            if (best is not null) return best;
        }

        return null;
    }

    /// <summary>
    /// Whether (x, y) lies in a dark run of about one module, with light runs of about one
    /// module either side and dark beyond them. Returns the run's centre.
    /// </summary>
    private static bool IsCentre(BitImage image, int x, int y, double module, bool vertical, out double centre)
    {
        centre = 0;
        var limit = vertical ? image.Height : image.Width;
        var pos = vertical ? y : x;
        bool At(int p) => vertical ? image[x, p] : image[p, y];
        if (pos < 0 || pos >= limit || !At(pos)) return false;

        var maxRun = (int)Math.Ceiling(module * 1.6) + 1;
        int lo = pos, hi = pos;
        while (lo - 1 >= 0 && At(lo - 1) && pos - lo < maxRun) lo--;
        while (hi + 1 < limit && At(hi + 1) && hi - pos < maxRun) hi++;
        if (!Close(hi - lo + 1, module)) return false;

        var left = 0;
        var p = lo - 1;
        while (p >= 0 && !At(p) && left <= maxRun) { left++; p--; }
        if (p < 0 || !Close(left, module)) return false;

        var right = 0;
        p = hi + 1;
        while (p < limit && !At(p) && right <= maxRun) { right++; p++; }
        if (p >= limit || !Close(right, module)) return false;

        centre = (lo + hi) / 2.0 + 0.5;
        return true;
    }

    private static bool Close(int run, double module) => Math.Abs(run - module) <= Math.Max(1.0, module * 0.6);
}
