using System.Globalization;
using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader;

/// <summary>
/// An image to read codes from, held as 8-bit luminance. Create one from a PNG or JPEG file with
/// <see cref="Decode(byte[], long)"/>, or from pixels decoded by any imaging library with
/// <see cref="FromPixels"/>.
/// </summary>
public sealed class BarcodeImage
{
    internal BarcodeImage(int width, int height, byte[] luminance)
    {
        Width = width;
        Height = height;
        Luminance = luminance;
    }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>One byte per pixel, row by row, 0 = black.</summary>
    internal byte[] Luminance { get; }

    /// <summary>
    /// Decodes an image file: PNG (any colour type and bit depth, interlaced or not) or JPEG
    /// (baseline or progressive, greyscale, YCbCr, RGB or CMYK). For other formats, decode the
    /// image with your imaging library and use <see cref="FromPixels"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The file is not a valid PNG or JPEG image, or is larger than <paramref name="maxPixels"/>.</exception>
    /// <exception cref="NotSupportedException">The file is a GIF, BMP or WebP image, or a lossless, arithmetic-coded or 12-bit JPEG.</exception>
    public static BarcodeImage Decode(byte[] file, long maxPixels = BarcodeReaderOptions.DefaultMaxImagePixels)
    {
        if (file is null) throw new ArgumentNullException(nameof(file));
        if (PngDecoder.IsPng(file)) return PngDecoder.Decode(file, maxPixels, nameof(file));
        if (JpegDecoder.IsJpeg(file)) return JpegDecoder.Decode(file, maxPixels, nameof(file));

        var name = DetectFormat(file);
        if (name is not null)
        {
            throw new NotSupportedException(
                $"{name} images are not supported; PNG and JPEG are. Decode the image with your imaging library and pass the pixels to BarcodeImage.FromPixels.");
        }

        throw new ArgumentException("The data is not a PNG or JPEG image.", nameof(file));
    }

    /// <summary>Reads and decodes an image file from a stream. See <see cref="Decode(byte[], long)"/>.</summary>
    public static BarcodeImage Decode(Stream stream, long maxPixels = BarcodeReaderOptions.DefaultMaxImagePixels)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Decode(buffer.ToArray(), maxPixels);
    }

    /// <summary>Reads and decodes an image file from disk. See <see cref="Decode(byte[], long)"/>.</summary>
    public static BarcodeImage Load(string path, long maxPixels = BarcodeReaderOptions.DefaultMaxImagePixels)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));
        return Decode(File.ReadAllBytes(path), maxPixels);
    }

    /// <summary>
    /// Wraps a raw pixel buffer, such as the pixels of a decoded JPEG or a camera frame.
    /// </summary>
    /// <param name="pixels">The pixels, row by row from the top.</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="format">The layout of each pixel.</param>
    /// <param name="stride">Bytes from the start of one row to the next; 0 means rows are packed with no padding.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pixels"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive, or the stride is shorter than a row.</exception>
    /// <exception cref="ArgumentException">The buffer is too small for the size given.</exception>
    public static BarcodeImage FromPixels(byte[] pixels, int width, int height, BarcodePixelFormat format, int stride = 0)
    {
        if (pixels is null) throw new ArgumentNullException(nameof(pixels));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");
        var bpp = format switch
        {
            BarcodePixelFormat.Gray8 => 1,
            BarcodePixelFormat.Rgb24 or BarcodePixelFormat.Bgr24 => 3,
            BarcodePixelFormat.Rgba32 or BarcodePixelFormat.Bgra32 => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown pixel format."),
        };
        if ((long)width * bpp > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width), width, "The image is too wide.");
        if (stride == 0) stride = width * bpp;
        if (stride < width * bpp) throw new ArgumentOutOfRangeException(nameof(stride), stride, "The stride is shorter than one row of pixels.");
        if ((long)stride * (height - 1) + (long)width * bpp > pixels.Length)
        {
            throw new ArgumentException(
                string.Format(CultureInfo.InvariantCulture, "The buffer holds {0} bytes, too few for {1}x{2} {3} pixels.", pixels.Length, width, height, format),
                nameof(pixels));
        }

        var luminance = new byte[(long)width * height];
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var o = y * width;
            switch (format)
            {
                case BarcodePixelFormat.Gray8:
                    Buffer.BlockCopy(pixels, row, luminance, o, width);
                    break;
                case BarcodePixelFormat.Rgb24:
                    for (var x = 0; x < width; x++, row += 3) luminance[o + x] = Composite(pixels[row], pixels[row + 1], pixels[row + 2], 255);
                    break;
                case BarcodePixelFormat.Bgr24:
                    for (var x = 0; x < width; x++, row += 3) luminance[o + x] = Composite(pixels[row + 2], pixels[row + 1], pixels[row], 255);
                    break;
                case BarcodePixelFormat.Rgba32:
                    for (var x = 0; x < width; x++, row += 4) luminance[o + x] = Composite(pixels[row], pixels[row + 1], pixels[row + 2], pixels[row + 3]);
                    break;
                default:
                    for (var x = 0; x < width; x++, row += 4) luminance[o + x] = Composite(pixels[row + 2], pixels[row + 1], pixels[row], pixels[row + 3]);
                    break;
            }
        }

        return new BarcodeImage(width, height, luminance);
    }

    /// <summary>Rec. 601 luma of a pixel, composited over white.</summary>
    internal static byte Composite(int r, int g, int b, int a)
    {
        var grey = (r * 299 + g * 587 + b * 114) / 1000;
        return (byte)((grey * a + 255 * (255 - a)) / 255);
    }

    internal static void CheckSize(int width, int height, long maxPixels, string paramName)
    {
        if ((long)width * height > maxPixels)
        {
            throw new ArgumentException(
                string.Format(CultureInfo.InvariantCulture, "The image is {0}x{1} pixels, more than the limit of {2} pixels.", width, height, maxPixels),
                paramName);
        }
    }

    private static string? DetectFormat(byte[] b)
    {
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return "GIF";
        if (b.Length >= 2 && b[0] == 'B' && b[1] == 'M') return "BMP";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "WebP";
        return null;
    }
}
