namespace TerraFluent.Barcode.Reader.Tests;

/// <summary>Geometric changes to test images: rotation, scaling, padding and noise.</summary>
internal static class ImageHelper
{
    public static BarcodeImage Png(BarcodeBuilder builder) => BarcodeImage.Decode(builder.ToPng());

    public static BarcodeImage Rotate90(BarcodeImage image, int quarterTurns)
    {
        var current = image;
        for (var q = 0; q < ((quarterTurns % 4) + 4) % 4; q++)
        {
            int w = current.Width, h = current.Height;
            var src = current.Luminance;
            var dst = new byte[w * h];
            // Clockwise: (x, y) -> (h - 1 - y, x).
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++) dst[x * h + (h - 1 - y)] = src[y * w + x];
            }

            current = BarcodeImage.FromPixels(dst, h, w, BarcodePixelFormat.Gray8);
        }

        return current;
    }

    public static BarcodeImage MirrorHorizontally(BarcodeImage image)
    {
        int w = image.Width, h = image.Height;
        var dst = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++) dst[y * w + x] = image.Luminance[y * w + (w - 1 - x)];
        }

        return BarcodeImage.FromPixels(dst, w, h, BarcodePixelFormat.Gray8);
    }

    /// <summary>Rotates by any angle about the centre, with bilinear interpolation, on a white canvas large enough to hold it.</summary>
    public static BarcodeImage Rotate(BarcodeImage image, double degrees)
    {
        var a = degrees * Math.PI / 180;
        double cos = Math.Cos(a), sin = Math.Sin(a);
        int w = image.Width, h = image.Height;
        var nw = (int)Math.Ceiling(Math.Abs(w * cos) + Math.Abs(h * sin)) + 2;
        var nh = (int)Math.Ceiling(Math.Abs(w * sin) + Math.Abs(h * cos)) + 2;
        var dst = new byte[nw * nh];
        for (var y = 0; y < nh; y++)
        {
            for (var x = 0; x < nw; x++)
            {
                double dx = x + 0.5 - nw / 2.0, dy = y + 0.5 - nh / 2.0;
                var sx = cos * dx + sin * dy + w / 2.0 - 0.5;
                var sy = -sin * dx + cos * dy + h / 2.0 - 0.5;
                dst[y * nw + x] = Bilinear(image, sx, sy);
            }
        }

        return BarcodeImage.FromPixels(dst, nw, nh, BarcodePixelFormat.Gray8);
    }

    /// <summary>Resizes by a non-integer factor with bilinear interpolation, so module edges are blurred grey.</summary>
    public static BarcodeImage Scale(BarcodeImage image, double factor)
    {
        var nw = (int)(image.Width * factor);
        var nh = (int)(image.Height * factor);
        var dst = new byte[nw * nh];
        for (var y = 0; y < nh; y++)
        {
            for (var x = 0; x < nw; x++) dst[y * nw + x] = Bilinear(image, (x + 0.5) / factor - 0.5, (y + 0.5) / factor - 0.5);
        }

        return BarcodeImage.FromPixels(dst, nw, nh, BarcodePixelFormat.Gray8);
    }

    /// <summary>Places the image on a larger canvas of the given grey level.</summary>
    public static BarcodeImage Pad(BarcodeImage image, int left, int top, int width, int height, byte background = 255)
    {
        var dst = Enumerable.Repeat(background, width * height).ToArray();
        for (var y = 0; y < image.Height; y++)
        {
            Buffer.BlockCopy(image.Luminance, y * image.Width, dst, (y + top) * width + left, image.Width);
        }

        return BarcodeImage.FromPixels(dst, width, height, BarcodePixelFormat.Gray8);
    }

    /// <summary>Adds uniform noise of ±<paramref name="amplitude"/> grey levels, reproducibly.</summary>
    public static BarcodeImage Noise(BarcodeImage image, int amplitude, int seed = 1)
    {
        var random = new Random(seed);
        var dst = image.Luminance.Select(v => (byte)Math.Max(0, Math.Min(255, v + random.Next(-amplitude, amplitude + 1)))).ToArray();
        return BarcodeImage.FromPixels(dst, image.Width, image.Height, BarcodePixelFormat.Gray8);
    }

    /// <summary>Compresses the grey range to [low, high] and adds a left-to-right brightness gradient.</summary>
    public static BarcodeImage Lighting(BarcodeImage image, int low, int high, int gradient)
    {
        int w = image.Width, h = image.Height;
        var dst = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var v = low + image.Luminance[y * w + x] * (high - low) / 255 + gradient * x / w - gradient / 2;
                dst[y * w + x] = (byte)Math.Max(0, Math.Min(255, v));
            }
        }

        return BarcodeImage.FromPixels(dst, w, h, BarcodePixelFormat.Gray8);
    }

    /// <summary>
    /// Views the image in perspective, as a camera held at an angle sees it: the top edge shrinks
    /// by <paramref name="topShrink"/> (a fraction of the width) and the right edge by
    /// <paramref name="rightShrink"/> (of the height), on a white canvas with a margin.
    /// </summary>
    public static BarcodeImage Perspective(BarcodeImage image, double topShrink, double rightShrink, int margin = 20)
    {
        int w = image.Width, h = image.Height;
        int nw = w + 2 * margin, nh = h + 2 * margin;
        double tx = topShrink * w / 2, ry = rightShrink * h / 2;
        var map = TerraFluent.Barcode.Reader.Common.PerspectiveTransform.QuadrilateralToQuadrilateral(
            margin + tx, margin, margin + w - tx, margin + ry, margin + w, margin + h - ry, margin, margin + h,
            0, 0, w, 0, w, h, 0, h);
        var dst = new byte[nw * nh];
        for (var y = 0; y < nh; y++)
        {
            for (var x = 0; x < nw; x++)
            {
                var (sx, sy) = map.Transform(x + 0.5, y + 0.5);
                dst[y * nw + x] = Bilinear(image, sx - 0.5, sy - 0.5);
            }
        }

        return BarcodeImage.FromPixels(dst, nw, nh, BarcodePixelFormat.Gray8);
    }

    /// <summary>A box blur of the given radius, twice over (close to a Gaussian), as an out-of-focus camera gives.</summary>
    public static BarcodeImage Blur(BarcodeImage image, int radius)
    {
        int w = image.Width, h = image.Height;
        var current = image.Luminance.Select(v => (double)v).ToArray();
        for (var pass = 0; pass < 2; pass++)
        {
            var horizontal = new double[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    double sum = 0;
                    for (var k = -radius; k <= radius; k++) sum += current[y * w + Math.Min(w - 1, Math.Max(0, x + k))];
                    horizontal[y * w + x] = sum / (2 * radius + 1);
                }
            }

            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    double sum = 0;
                    for (var k = -radius; k <= radius; k++) sum += horizontal[Math.Min(h - 1, Math.Max(0, y + k)) * w + x];
                    current[y * w + x] = sum / (2 * radius + 1);
                }
            }
        }

        return BarcodeImage.FromPixels(current.Select(v => (byte)Math.Round(v)).ToArray(), w, h, BarcodePixelFormat.Gray8);
    }

    /// <summary>A phone photo, roughly: perspective, a little blur, uneven light and sensor noise.</summary>
    public static BarcodeImage Camera(BarcodeImage image, double tilt = 0.15, int blur = 1, int gradient = 60) =>
        Noise(Lighting(Blur(Perspective(image, tilt, tilt * 0.6), blur), 40, 220, gradient), 12);

    private static byte Bilinear(BarcodeImage image, double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        double At(int px, int py) => px < 0 || py < 0 || px >= image.Width || py >= image.Height ? 255 : image.Luminance[py * image.Width + px];
        var v = At(x0, y0) * (1 - fx) * (1 - fy) + At(x0 + 1, y0) * fx * (1 - fy) + At(x0, y0 + 1) * (1 - fx) * fy + At(x0 + 1, y0 + 1) * fx * fy;
        return (byte)Math.Round(v);
    }
}
