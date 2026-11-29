using System.IO.Compression;

namespace TerraFluent.Barcode.Reader.Imaging;

/// <summary>
/// Reads a PNG file (any colour type and bit depth, interlaced or not) straight into
/// luminance, composited over white. Uses only the framework's DeflateStream.
/// </summary>
internal static class PngDecoder
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    // Adam7 passes: x start, y start, x step, y step.
    private static readonly int[][] Adam7 =
    {
        new[] { 0, 0, 8, 8 }, new[] { 4, 0, 8, 8 }, new[] { 0, 4, 4, 8 }, new[] { 2, 0, 4, 4 },
        new[] { 0, 2, 2, 4 }, new[] { 1, 0, 2, 2 }, new[] { 0, 1, 1, 2 },
    };

    public static bool IsPng(byte[] data) => data.Length >= 8 && data.Take(8).SequenceEqual(Signature);

    public static BarcodeImage Decode(byte[] data, long maxPixels, string paramName)
    {
        if (!IsPng(data)) throw new ArgumentException("The image is not a PNG file.", paramName);

        int width = 0, height = 0, bitDepth = 0, colourType = -1, interlace = 0;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        var pos = 8;
        var sawEnd = false;
        while ((long)pos + 8 <= data.Length)
        {
            var length = ReadInt32(data, pos);
            var type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            pos += 8;
            if (length < 0 || (long)pos + length + 4 > data.Length) throw new ArgumentException("The PNG file is truncated.", paramName);

            switch (type)
            {
                case "IHDR":
                    if (length < 13) throw new ArgumentException("The PNG header is invalid.", paramName);
                    width = ReadInt32(data, pos);
                    height = ReadInt32(data, pos + 4);
                    bitDepth = data[pos + 8];
                    colourType = data[pos + 9];
                    interlace = data[pos + 12];
                    break;
                case "PLTE":
                    palette = new byte[length];
                    Buffer.BlockCopy(data, pos, palette, 0, length);
                    break;
                case "tRNS":
                    transparency = new byte[length];
                    Buffer.BlockCopy(data, pos, transparency, 0, length);
                    break;
                case "IDAT":
                    idat.Write(data, pos, length);
                    break;
                case "IEND":
                    sawEnd = true;
                    break;
            }

            pos += length + 4; // data + CRC
            if (sawEnd) break;
        }

        var channels = colourType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        var validDepth = colourType switch
        {
            0 => bitDepth is 1 or 2 or 4 or 8 or 16,
            3 => bitDepth is 1 or 2 or 4 or 8,
            2 or 4 or 6 => bitDepth is 8 or 16,
            _ => false,
        };
        if (width <= 0 || height <= 0 || channels == 0 || !validDepth || interlace > 1)
        {
            throw new ArgumentException("The PNG header is invalid or uses an unsupported format.", paramName);
        }

        BarcodeImage.CheckSize(width, height, maxPixels, paramName);
        if (colourType == 3 && palette is null) throw new ArgumentException("The PNG image has no palette.", paramName);
        if (idat.Length < 2) throw new ArgumentException("The PNG image has no pixel data.", paramName);

        var bitsPerPixel = channels * bitDepth;
        var bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        var passes = interlace == 1 ? Adam7 : new[] { new[] { 0, 0, 1, 1 } };

        long expected = 0;
        foreach (var p in passes)
        {
            var (pw, ph) = PassSize(p, width, height);
            if (pw > 0 && ph > 0) expected += (Stride(pw, bitsPerPixel) + 1L) * ph;
        }

        var raw = Inflate(idat.ToArray(), expected, paramName);
        var luminance = new byte[width * height];
        var offset = 0;
        foreach (var p in passes)
        {
            var (pw, ph) = PassSize(p, width, height);
            if (pw == 0 || ph == 0) continue;
            var stride = Stride(pw, bitsPerPixel);
            var previous = new byte[stride];
            var current = new byte[stride];
            for (var py = 0; py < ph; py++)
            {
                var filter = raw[offset];
                Buffer.BlockCopy(raw, offset + 1, current, 0, stride);
                offset += stride + 1;
                Unfilter(filter, current, previous, bytesPerPixel, paramName);
                var y = p[1] + py * p[3];
                for (var px = 0; px < pw; px++)
                {
                    var x = p[0] + px * p[2];
                    luminance[y * width + x] = Luminance(current, px, colourType, bitDepth, palette, transparency);
                }

                (previous, current) = (current, previous);
            }
        }

        return new BarcodeImage(width, height, luminance);
    }

    private static (int Width, int Height) PassSize(int[] pass, int width, int height) =>
        ((width - pass[0] + pass[2] - 1) / pass[2], (height - pass[1] + pass[3] - 1) / pass[3]);

    private static int Stride(int width, int bitsPerPixel) => (int)(((long)width * bitsPerPixel + 7) / 8);

    private static byte[] Inflate(byte[] zlib, long expected, string paramName)
    {
        if (expected > int.MaxValue) throw new ArgumentException("The PNG image is too large.", paramName);
        try
        {
            using var input = new MemoryStream(zlib, 2, zlib.Length - 2); // skip the zlib header
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            var result = new byte[expected];
            var read = 0;
            while (read < expected)
            {
                var n = deflate.Read(result, read, (int)expected - read);
                if (n == 0) break;
                read += n;
            }

            if (read < expected) throw new ArgumentException("The PNG pixel data is truncated.", paramName);
            return result;
        }
        catch (InvalidDataException ex)
        {
            throw new ArgumentException("The PNG pixel data is corrupt.", paramName, ex);
        }
    }

    private static void Unfilter(byte filter, byte[] row, byte[] above, int bpp, string paramName)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = bpp; i < row.Length; i++) row[i] += row[i - bpp];
                return;
            case 2:
                for (var i = 0; i < row.Length; i++) row[i] += above[i];
                return;
            case 3:
                for (var i = 0; i < row.Length; i++) row[i] += (byte)(((i >= bpp ? row[i - bpp] : 0) + above[i]) >> 1);
                return;
            case 4:
                for (var i = 0; i < row.Length; i++)
                {
                    int a = i >= bpp ? row[i - bpp] : 0, b = above[i], c = i >= bpp ? above[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    row[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }

                return;
            default:
                throw new ArgumentException("The PNG pixel data uses an unknown filter.", paramName);
        }
    }

    private static byte Luminance(byte[] row, int x, int colourType, int bitDepth, byte[]? palette, byte[]? trns)
    {
        int Sample(int index)
        {
            if (bitDepth == 8) return row[index];
            if (bitDepth == 16) return (row[index * 2] << 8) | row[index * 2 + 1];
            var bit = index * bitDepth;
            return (row[bit >> 3] >> (8 - bitDepth - (bit & 7))) & ((1 << bitDepth) - 1);
        }

        var max = (1 << bitDepth) - 1;
        int To8(int value) => bitDepth == 16 ? value >> 8 : value * 255 / max;

        int r, g, b, a;
        switch (colourType)
        {
            case 0:
            {
                var v = Sample(x);
                r = g = b = To8(v);
                a = trns is { Length: >= 2 } && v == ((trns[0] << 8) | trns[1]) ? 0 : 255;
                break;
            }

            case 2:
            {
                int sr = Sample(x * 3), sg = Sample(x * 3 + 1), sb = Sample(x * 3 + 2);
                r = To8(sr);
                g = To8(sg);
                b = To8(sb);
                var keyed = trns is { Length: >= 6 } && sr == ((trns[0] << 8) | trns[1]) && sg == ((trns[2] << 8) | trns[3]) && sb == ((trns[4] << 8) | trns[5]);
                a = keyed ? 0 : 255;
                break;
            }

            case 3:
            {
                var index = Sample(x);
                if (index * 3 + 2 < palette!.Length)
                {
                    r = palette[index * 3];
                    g = palette[index * 3 + 1];
                    b = palette[index * 3 + 2];
                }
                else
                {
                    r = g = b = 0;
                }

                a = trns is not null && index < trns.Length ? trns[index] : 255;
                break;
            }

            case 4:
                r = g = b = To8(Sample(x * 2));
                a = To8(Sample(x * 2 + 1));
                break;

            default:
                r = To8(Sample(x * 4));
                g = To8(Sample(x * 4 + 1));
                b = To8(Sample(x * 4 + 2));
                a = To8(Sample(x * 4 + 3));
                break;
        }

        return BarcodeImage.Composite(r, g, b, a);
    }

    private static int ReadInt32(byte[] b, int offset) => (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];
}
