using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Decodes sampled Micro QR (ISO/IEC 18004) and rMQR (ISO/IEC 23941) module grids: format
/// information, unmasking, codeword placement, Reed-Solomon correction and the bit stream,
/// whose mode indicators and character counts are shorter than in QR codes.
/// </summary>
internal static class CompactQrDecoder
{
    internal sealed class Decoded
    {
        public Decoded(QrBitstreamParser.Parsed parsed, QrErrorCorrectionLevel level, int errorsCorrected)
        {
            Parsed = parsed;
            Level = level;
            ErrorsCorrected = errorsCorrected;
        }

        public QrBitstreamParser.Parsed Parsed { get; }
        public QrErrorCorrectionLevel Level { get; }
        public int ErrorsCorrected { get; }
    }

    // Micro QR, ISO/IEC 18004:2015 Tables 7 and 13: (version, level, data bits, error-correction codewords) by symbol number.
    private static readonly (int Version, QrErrorCorrectionLevel Level, int DataBits, int Ecc)[] MicroSymbols =
    {
        (1, QrErrorCorrectionLevel.L, 20, 2),
        (2, QrErrorCorrectionLevel.L, 40, 5),
        (2, QrErrorCorrectionLevel.M, 32, 6),
        (3, QrErrorCorrectionLevel.L, 84, 6),
        (3, QrErrorCorrectionLevel.M, 68, 8),
        (4, QrErrorCorrectionLevel.L, 128, 8),
        (4, QrErrorCorrectionLevel.M, 112, 10),
        (4, QrErrorCorrectionLevel.Q, 80, 14),
    };

    // Micro QR mask patterns 00-11 are QR masks 001, 100, 110 and 111.
    private static readonly int[] MicroMasks = { 1, 4, 6, 7 };

    /// <summary>An rMQR version: size, character count widths (numeric, alphanumeric, byte), total codewords, and data codewords and blocks at M and H.</summary>
    internal readonly struct RmqrVersion
    {
        public RmqrVersion(int height, int width, int numericBits, int alphanumericBits, int byteBits, int total, int dataM, int blocksM, int dataH, int blocksH)
        {
            Height = height;
            Width = width;
            CountBits = new[] { numericBits, alphanumericBits, byteBits };
            Total = total;
            DataM = dataM;
            BlocksM = blocksM;
            DataH = dataH;
            BlocksH = blocksH;
        }

        public int Height { get; }
        public int Width { get; }
        public int[] CountBits { get; }
        public int Total { get; }
        public int DataM { get; }
        public int BlocksM { get; }
        public int DataH { get; }
        public int BlocksH { get; }
    }

    // ISO/IEC 23941 Tables 3, 6 and 8, indexed by the 5-bit version indicator.
    internal static readonly RmqrVersion[] RmqrVersions =
    {
        new(7, 43, 4, 3, 3, 13, 6, 1, 3, 1),
        new(7, 59, 5, 5, 4, 21, 12, 1, 7, 1),
        new(7, 77, 6, 5, 5, 32, 20, 1, 10, 1),
        new(7, 99, 7, 6, 5, 44, 28, 1, 14, 1),
        new(7, 139, 7, 6, 6, 68, 44, 1, 24, 2),
        new(9, 43, 5, 5, 4, 21, 12, 1, 7, 1),
        new(9, 59, 6, 5, 5, 33, 21, 1, 11, 1),
        new(9, 77, 7, 6, 5, 49, 31, 1, 17, 2),
        new(9, 99, 7, 6, 6, 66, 42, 1, 22, 2),
        new(9, 139, 8, 7, 6, 99, 63, 2, 33, 3),
        new(11, 27, 4, 4, 3, 15, 7, 1, 5, 1),
        new(11, 43, 6, 5, 5, 31, 19, 1, 11, 1),
        new(11, 59, 7, 6, 5, 47, 31, 1, 15, 2),
        new(11, 77, 7, 6, 6, 67, 43, 1, 23, 2),
        new(11, 99, 8, 7, 6, 89, 57, 2, 29, 2),
        new(11, 139, 8, 7, 7, 132, 84, 2, 42, 3),
        new(13, 27, 5, 5, 4, 21, 12, 1, 7, 1),
        new(13, 43, 6, 6, 5, 41, 27, 1, 13, 1),
        new(13, 59, 7, 6, 6, 60, 38, 1, 20, 2),
        new(13, 77, 7, 7, 6, 85, 53, 2, 29, 2),
        new(13, 99, 8, 7, 7, 113, 73, 2, 35, 3),
        new(13, 139, 8, 8, 7, 166, 106, 3, 54, 4),
        new(15, 43, 7, 6, 6, 51, 33, 1, 15, 2),
        new(15, 59, 7, 7, 6, 74, 48, 1, 26, 2),
        new(15, 77, 8, 7, 7, 103, 67, 2, 31, 3),
        new(15, 99, 8, 7, 7, 136, 88, 2, 48, 4),
        new(15, 139, 9, 8, 7, 199, 127, 3, 69, 5),
        new(17, 43, 7, 6, 6, 61, 39, 1, 21, 2),
        new(17, 59, 8, 7, 6, 88, 56, 2, 28, 2),
        new(17, 77, 8, 7, 7, 122, 78, 2, 38, 3),
        new(17, 99, 8, 8, 7, 160, 100, 3, 56, 4),
        new(17, 139, 9, 8, 8, 232, 152, 4, 76, 6),
    };

    private static readonly int[] MicroFormatWords = BuildWords(32, 10, 0x537);
    private static readonly int[] RmqrFormatWords = BuildWords(64, 12, 0x1F25);

    /// <summary>The Micro QR symbol number (0-7) and mask (0-3) from the 15 format bits as read, or <c>null</c>.</summary>
    public static (int Number, int Mask)? MicroFormat(int bits)
    {
        var data = Nearest(bits ^ 0x4445, MicroFormatWords);
        return data is int d ? (d >> 2, d & 3) : null;
    }

    /// <summary>The symbol size of a Micro QR symbol number.</summary>
    public static int MicroSize(int number) => MicroSymbols[number].Version * 2 + 9;

    /// <summary>The rMQR version index (0-31) and level from the 18 format bits of the copy beside the finder, or <c>null</c>.</summary>
    public static (int Index, bool High)? RmqrFormat(int bits, bool subFinderCopy)
    {
        var data = Nearest(bits ^ (subFinderCopy ? 0x20A7B : 0x1FAB2), RmqrFormatWords);
        return data is int d && (d & 31) < RmqrVersions.Length ? (d & 31, (d >> 5) != 0) : null;
    }

    public static Decoded? DecodeMicro(bool[] grid, int number, int mask)
    {
        var (version, level, dataBits, ecc) = MicroSymbols[number];
        var size = version * 2 + 9;
        var function = new bool[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++) function[y * size + x] = x == 0 || y == 0 || (x <= 8 && y <= 8);
        }

        var totalBits = dataBits + ecc * 8;
        var stream = ReadPlacement(grid, function, size, size, size - 1, totalBits, (x, y) => QrTables.MaskInverts(MicroMasks[mask], x, y));

        // The data, with a final 4-bit codeword (M1, M3) as the high nibble of its byte, then the error-correction codewords.
        var dataWords = (dataBits + 7) / 8;
        var block = new int[dataWords + ecc];
        for (var i = 0; i < dataBits; i++)
        {
            if (stream[i]) block[i >> 3] |= 0x80 >> (i & 7);
        }

        for (var i = 0; i < ecc * 8; i++)
        {
            if (stream[dataBits + i]) block[dataWords + (i >> 3)] |= 0x80 >> (i & 7);
        }

        var corrected = ReedSolomonDecoder.Decode(GaloisField.QrCode, block, ecc);
        if (corrected < 0 || (version == 1 && corrected > 0)) return null; // M1 has error detection only

        var data = new byte[dataWords];
        for (var i = 0; i < dataWords; i++) data[i] = (byte)block[i];
        var parsed = ParseMicro(data, dataBits, version);
        return parsed is null ? null : new Decoded(parsed, level, corrected);
    }

    public static Decoded? DecodeRmqr(bool[] grid, int index, bool high)
    {
        var info = RmqrVersions[index];
        int w = info.Width, h = info.Height;
        var function = RmqrFunctionPatterns(w, h);
        var stream = ReadPlacement(grid, function, w, h, w - 2, info.Total * 8, (x, y) => (y / 2 + x / 3) % 2 == 0);
        var codewords = new int[info.Total];
        for (var i = 0; i < info.Total * 8; i++)
        {
            if (stream[i]) codewords[i >> 3] |= 0x80 >> (i & 7);
        }

        var dataCount = high ? info.DataH : info.DataM;
        var blocks = high ? info.BlocksH : info.BlocksM;
        var eccLen = (info.Total - dataCount) / blocks;
        var shortLen = dataCount / blocks;
        var shortBlocks = blocks - dataCount % blocks;
        var lengths = new int[blocks];
        for (var b = 0; b < blocks; b++) lengths[b] = shortLen + (b < shortBlocks ? 0 : 1);

        // Data codewords are interleaved across the blocks (short blocks first), then the error-correction codewords.
        var blockWords = new int[blocks][];
        for (var b = 0; b < blocks; b++) blockWords[b] = new int[lengths[b] + eccLen];
        var k = 0;
        for (var i = 0; i <= shortLen; i++)
        {
            for (var b = 0; b < blocks; b++)
            {
                if (i < lengths[b]) blockWords[b][i] = codewords[k++];
            }
        }

        for (var i = 0; i < eccLen; i++)
        {
            for (var b = 0; b < blocks; b++) blockWords[b][lengths[b] + i] = codewords[k++];
        }

        var data = new byte[dataCount];
        var corrected = 0;
        var at = 0;
        for (var b = 0; b < blocks; b++)
        {
            var fixedCount = ReedSolomonDecoder.Decode(GaloisField.QrCode, blockWords[b], eccLen);
            if (fixedCount < 0) return null;
            corrected += fixedCount;
            for (var i = 0; i < lengths[b]; i++) data[at++] = (byte)blockWords[b][i];
        }

        var parsed = ParseRmqr(data, info);
        return parsed is null ? null : new Decoded(parsed, high ? QrErrorCorrectionLevel.H : QrErrorCorrectionLevel.M, corrected);
    }

    /// <summary>
    /// Reads <paramref name="bitCount"/> bits from two-module-wide columns, starting at
    /// <paramref name="firstColumn"/> and alternating up and down, skipping function modules.
    /// </summary>
    private static bool[] ReadPlacement(bool[] grid, bool[] function, int width, int height, int firstColumn, int bitCount, Func<int, int, bool> mask)
    {
        var bits = new bool[bitCount];
        var i = 0;
        var upward = true;
        for (var right = firstColumn; right >= 1 && i < bitCount; right -= 2)
        {
            for (var step = 0; step < height; step++)
            {
                var y = upward ? height - 1 - step : step;
                for (var j = 0; j < 2 && i < bitCount; j++)
                {
                    var x = right - j;
                    var index = y * width + x;
                    if (function[index]) continue;
                    bits[i++] = grid[index] ^ mask(x, y);
                }
            }

            upward = !upward;
        }

        return bits;
    }

    /// <summary>Finder, sub-finder, alignment, corner and timing patterns and the two format areas of an rMQR symbol.</summary>
    internal static bool[] RmqrFunctionPatterns(int w, int h)
    {
        var f = new bool[w * h];
        void Mark(int x, int y)
        {
            if (x >= 0 && y >= 0 && x < w && y < h) f[y * w + x] = true;
        }

        for (var y = 0; y <= 7; y++)
        {
            for (var x = 0; x <= 7; x++) Mark(x, y);
        }

        for (var y = h - 5; y < h; y++)
        {
            for (var x = w - 5; x < w; x++) Mark(x, y);
        }

        foreach (var cx in RmqrAlignmentColumns(w))
        {
            for (var dy = 0; dy < 3; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    Mark(cx + dx, dy);
                    Mark(cx + dx, h - 1 - dy);
                }
            }

            for (var y = 0; y < h; y++) Mark(cx, y);
        }

        Mark(w - 2, 0);
        Mark(w - 2, 1);
        Mark(w - 1, 1);
        Mark(1, h - 1);
        Mark(2, h - 1);
        if (h >= 11) Mark(1, h - 2);
        for (var x = 0; x < w; x++)
        {
            Mark(x, 0);
            Mark(x, h - 1);
        }

        for (var y = 0; y < h; y++)
        {
            Mark(0, y);
            Mark(w - 1, y);
        }

        for (var n = 0; n < 18; n++)
        {
            Mark(8 + n / 5, 1 + n % 5);
            if (n < 15) Mark(w - 8 + n / 5, h - 6 + n % 5);
            else Mark(w - 5 + n - 15, h - 6);
        }

        return f;
    }

    /// <summary>Alignment pattern centre columns by rMQR symbol width.</summary>
    internal static int[] RmqrAlignmentColumns(int width) => width switch
    {
        43 => new[] { 21 },
        59 => new[] { 19, 39 },
        77 => new[] { 25, 51 },
        99 => new[] { 23, 49, 75 },
        139 => new[] { 27, 55, 83, 111 },
        _ => Array.Empty<int>(),
    };

    /// <summary>
    /// Micro QR bit stream: a (version - 1)-bit mode indicator (numeric 0, alphanumeric 1,
    /// byte 2, Kanji 3) and a character count whose width grows with the version; the
    /// terminator is 2 x version + 1 zero bits, or whatever is left of the capacity.
    /// </summary>
    private static QrBitstreamParser.Parsed? ParseMicro(byte[] data, int bitCount, int version)
    {
        var reader = new BitReader(data, bitCount);
        using var text = new TextDecoder();
        var terminator = version * 2 + 1;
        try
        {
            while (reader.Available > 0)
            {
                if (reader.Peek(Math.Min(terminator, reader.Available)) == 0) break;
                var mode = version == 1 ? 0 : reader.Read(version - 1);
                switch (mode)
                {
                    case 0:
                        if (!QrBitstreamParser.ReadNumeric(reader, reader.Read(version + 2), text)) return null;
                        break;
                    case 1:
                        if (!QrBitstreamParser.ReadAlphanumeric(reader, reader.Read(version + 1), text, gs1: false)) return null;
                        break;
                    case 2:
                        var count = reader.Read(version + 1);
                        if (count * 8 > reader.Available) return null;
                        for (var i = 0; i < count; i++) text.AppendByte((byte)reader.Read(8));
                        break;
                    default:
                        if (!QrBitstreamParser.ReadKanji(reader, reader.Read(version), text)) return null;
                        break;
                }
            }
        }
        catch (InvalidOperationException)
        {
            return null; // a count field ran past the end of the data
        }

        return new QrBitstreamParser.Parsed(text.Text(), text.Bytes(), "]Q1", false);
    }

    /// <summary>
    /// rMQR bit stream: 3-bit mode indicators (terminator 0, numeric 1, alphanumeric 2, byte 3,
    /// Kanji 4, FNC1 in first position 5, in second position 6, ECI 7) and character counts
    /// whose widths depend on the symbol size.
    /// </summary>
    private static QrBitstreamParser.Parsed? ParseRmqr(byte[] data, RmqrVersion info)
    {
        var reader = new BitReader(data);
        using var text = new TextDecoder();
        bool fnc1First = false, fnc1Second = false;
        try
        {
            while (reader.Available >= 3)
            {
                var mode = reader.Read(3);
                if (mode == 0) break;
                switch (mode)
                {
                    case 1:
                        if (!QrBitstreamParser.ReadNumeric(reader, reader.Read(info.CountBits[0]), text)) return null;
                        break;
                    case 2:
                        if (!QrBitstreamParser.ReadAlphanumeric(reader, reader.Read(info.CountBits[1]), text, fnc1First || fnc1Second)) return null;
                        break;
                    case 3:
                        var count = reader.Read(info.CountBits[2]);
                        if (count * 8 > reader.Available) return null;
                        for (var i = 0; i < count; i++) text.AppendByte((byte)reader.Read(8));
                        break;
                    case 5:
                        fnc1First = true;
                        break;
                    case 6:
                        fnc1Second = true;
                        reader.Read(8); // application indicator
                        break;
                    case 7:
                        var eci = QrBitstreamParser.ReadEciDesignator(reader);
                        if (eci < 0) return null;
                        text.SetEci(eci);
                        break;
                    default:
                        return null; // Kanji: not read yet
                }
            }
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var modifier = fnc1First ? (text.SawEci ? 4 : 3) : fnc1Second ? (text.SawEci ? 6 : 5) : (text.SawEci ? 2 : 1);
        return new QrBitstreamParser.Parsed(text.Text(), text.Bytes(), "]Q" + modifier, fnc1First);
    }

    /// <summary>The data value whose BCH code word is nearest to <paramref name="bits"/>, within 3 bit errors.</summary>
    private static int? Nearest(int bits, int[] words)
    {
        int? best = null;
        var bestDistance = 4;
        for (var data = 0; data < words.Length; data++)
        {
            var d = QrTables.BitCount(bits ^ words[data]);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = data;
            }
        }

        return best;
    }

    private static int[] BuildWords(int count, int checkBits, int generator)
    {
        var words = new int[count];
        for (var data = 0; data < count; data++)
        {
            var rem = data;
            for (var i = 0; i < checkBits; i++) rem = (rem << 1) ^ ((rem >> (checkBits - 1)) * generator);
            words[data] = data << checkBits | rem;
        }

        return words;
    }
}
