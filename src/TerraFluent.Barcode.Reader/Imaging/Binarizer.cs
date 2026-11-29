namespace TerraFluent.Barcode.Reader.Imaging;

/// <summary>Turns luminance into dark and light pixels.</summary>
internal static class Binarizer
{
    /// <summary>
    /// One threshold for the whole image, chosen by Otsu's method (the split that
    /// maximises the variance between the two classes). Right for generated codes,
    /// screenshots and evenly lit scans.
    /// </summary>
    public static BitImage Global(BarcodeImage image)
    {
        var lum = image.Luminance;
        var threshold = OtsuThreshold(lum);
        var bits = new byte[lum.Length];
        for (var i = 0; i < lum.Length; i++) bits[i] = lum[i] <= threshold ? (byte)1 : (byte)0;
        return new BitImage(image.Width, image.Height, bits) { Grey = lum, Threshold = threshold };
    }

    /// <summary>
    /// Compares each pixel with the mean of the square around it, so shadows and
    /// gradients do not swallow parts of the code. Flat areas (little local
    /// contrast) fall back to the global threshold.
    /// </summary>
    public static BitImage Local(BarcodeImage image)
    {
        int w = image.Width, h = image.Height;
        var lum = image.Luminance;
        var global = OtsuThreshold(lum);
        var radius = Math.Max(8, Math.Min(w, h) / 16);

        // Summed-area tables of luminance and its square, one row and column larger than the image.
        var sum = new long[(w + 1) * (h + 1)];
        var sq = new long[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            long rowSum = 0, rowSq = 0;
            for (var x = 0; x < w; x++)
            {
                int v = lum[y * w + x];
                rowSum += v;
                rowSq += v * v;
                sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + rowSum;
                sq[(y + 1) * (w + 1) + x + 1] = sq[y * (w + 1) + x + 1] + rowSq;
            }
        }

        var bits = new byte[lum.Length];
        for (var y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius), y1 = Math.Min(h, y + radius + 1);
            for (var x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius), x1 = Math.Min(w, x + radius + 1);
                long n = (long)(x1 - x0) * (y1 - y0);
                var s = sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0];
                var s2 = sq[y1 * (w + 1) + x1] - sq[y0 * (w + 1) + x1] - sq[y1 * (w + 1) + x0] + sq[y0 * (w + 1) + x0];
                var mean = (double)s / n;
                var variance = (double)s2 / n - mean * mean;
                int v = lum[y * w + x];
                var dark = variance < 18 * 18 ? v <= global : v < mean - 4;
                bits[y * w + x] = dark ? (byte)1 : (byte)0;
            }
        }

        return new BitImage(w, h, bits);
    }

    internal static int OtsuThreshold(byte[] lum)
    {
        var histogram = new long[256];
        foreach (var v in lum) histogram[v]++;

        long total = lum.Length;
        double sumAll = 0;
        for (var i = 0; i < 256; i++) sumAll += i * (double)histogram[i];

        double sumBackground = 0, best = -1;
        long weightBackground = 0;
        var threshold = 127;
        for (var t = 0; t < 256; t++)
        {
            weightBackground += histogram[t];
            if (weightBackground == 0) continue;
            var weightForeground = total - weightBackground;
            if (weightForeground == 0) break;
            sumBackground += t * (double)histogram[t];
            var meanBackground = sumBackground / weightBackground;
            var meanForeground = (sumAll - sumBackground) / weightForeground;
            var between = (double)weightBackground * weightForeground * (meanBackground - meanForeground) * (meanBackground - meanForeground);
            if (between > best)
            {
                best = between;
                threshold = t;
            }
        }

        // A plain image (one level only) has no split: call everything light.
        return best <= 0 ? -1 : threshold;
    }
}
