using System.IO.Compression;

namespace TerraFluent.Barcode.Reader.Tests;

/// <summary>Writes PNG files in the colour types, bit depths and interlacing that encoders other than ours produce.</summary>
internal static class TestPng
{
    /// <summary>Encodes 8-bit grey <paramref name="grey"/> pixels as the given PNG colour type and depth.</summary>
    public static byte[] Encode(byte[] grey, int width, int height, int colourType, int bitDepth, bool interlaced = false, int filter = 0)
    {
        var channels = colourType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var bitsPerPixel = channels * bitDepth;
        var bpp = Math.Max(1, bitsPerPixel / 8);

        byte[] Row(int[] xs, int y)
        {
            var row = new byte[(xs.Length * bitsPerPixel + 7) / 8];
            for (var i = 0; i < xs.Length; i++)
            {
                var g = grey[y * width + xs[i]];
                for (var c = 0; c < channels; c++)
                {
                    int sample = colourType switch
                    {
                        3 => g < 128 ? 0 : 1, // palette: 0 = black, 1 = white
                        4 or 6 when c == channels - 1 => (1 << bitDepth) - 1, // opaque
                        _ => bitDepth == 16 ? g * 257 : g * ((1 << bitDepth) - 1) / 255,
                    };
                    var bit = (i * channels + c) * bitDepth;
                    if (bitDepth == 16)
                    {
                        row[bit / 8] = (byte)(sample >> 8);
                        row[bit / 8 + 1] = (byte)sample;
                    }
                    else if (bitDepth == 8)
                    {
                        row[bit / 8] = (byte)sample;
                    }
                    else
                    {
                        row[bit >> 3] |= (byte)(sample << (8 - bitDepth - (bit & 7)));
                    }
                }
            }

            return row;
        }

        var raw = new MemoryStream();
        void WritePass(int x0, int y0, int dx, int dy)
        {
            var xs = Enumerable.Range(0, Math.Max(0, (width - x0 + dx - 1) / dx)).Select(i => x0 + i * dx).ToArray();
            if (xs.Length == 0) return;
            byte[]? previous = null;
            for (var y = y0; y < height; y += dy)
            {
                var row = Row(xs, y);
                var filtered = new byte[row.Length];
                for (var i = 0; i < row.Length; i++)
                {
                    int a = i >= bpp ? row[i - bpp] : 0, b = previous?[i] ?? 0, c = i >= bpp ? previous?[i - bpp] ?? 0 : 0;
                    filtered[i] = filter switch
                    {
                        1 => (byte)(row[i] - a),
                        2 => (byte)(row[i] - b),
                        3 => (byte)(row[i] - ((a + b) >> 1)),
                        4 => (byte)(row[i] - Paeth(a, b, c)),
                        _ => row[i],
                    };
                }

                raw.WriteByte((byte)filter);
                raw.Write(filtered, 0, filtered.Length);
                previous = row;
            }
        }

        if (interlaced)
        {
            foreach (var p in new[] { (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2) }) WritePass(p.Item1, p.Item2, p.Item3, p.Item4);
        }
        else
        {
            WritePass(0, 0, 1, 1);
        }

        var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        var header = new byte[13];
        Put32(header, 0, width);
        Put32(header, 4, height);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colourType;
        header[12] = (byte)(interlaced ? 1 : 0);
        Chunk(png, "IHDR", header);
        if (colourType == 3) Chunk(png, "PLTE", new byte[] { 0, 0, 0, 255, 255, 255 });

        var zlib = new MemoryStream();
        zlib.WriteByte(0x78);
        zlib.WriteByte(0x9C);
        using (var deflate = new DeflateStream(zlib, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = raw.ToArray();
            deflate.Write(bytes, 0, bytes.Length);
        }

        zlib.Write(new byte[4], 0, 4); // Adler-32 is not checked by the reader
        Chunk(png, "IDAT", zlib.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var length = new byte[4];
        Put32(length, 0, data.Length);
        s.Write(length, 0, 4);
        s.Write(System.Text.Encoding.ASCII.GetBytes(type), 0, 4);
        s.Write(data, 0, data.Length);
        s.Write(new byte[4], 0, 4); // CRC is not checked by the reader
    }

    private static void Put32(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 24);
        b[o + 1] = (byte)(v >> 16);
        b[o + 2] = (byte)(v >> 8);
        b[o + 3] = (byte)v;
    }
}
