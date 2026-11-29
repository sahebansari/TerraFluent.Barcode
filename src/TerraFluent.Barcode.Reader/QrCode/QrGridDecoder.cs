using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Decodes a sampled QR code module grid: format and version information,
/// unmasking, codeword placement, block de-interleaving and Reed-Solomon correction.
/// </summary>
internal static class QrGridDecoder
{
    internal sealed class Decoded
    {
        public Decoded(int version, QrErrorCorrectionLevel level, byte[] data, int errorsCorrected)
        {
            Version = version;
            Level = level;
            Data = data;
            ErrorsCorrected = errorsCorrected;
        }

        public int Version { get; }
        public QrErrorCorrectionLevel Level { get; }
        public byte[] Data { get; }
        public int ErrorsCorrected { get; }
    }

    /// <summary>
    /// The version the grid's version-information blocks name, for grids of version 7 and
    /// above, or <c>null</c> if neither block is readable. The detector uses it to correct
    /// a grid size estimated from the finder patterns.
    /// </summary>
    public static int? ReadVersion(bool[] grid, int size)
    {
        if (size < 45) return (size - 17) / 4;
        int bitsA = 0, bitsB = 0;
        for (var i = 0; i < 18; i++)
        {
            int a = size - 11 + i % 3, b = i / 3;
            if (grid[b * size + a]) bitsA |= 1 << i;
            if (grid[a * size + b]) bitsB |= 1 << i;
        }

        int? best = null;
        var bestDistance = 4;
        for (var version = 7; version <= 40; version++)
        {
            var d = Math.Min(QrTables.BitCount(bitsA ^ QrTables.VersionWords[version]), QrTables.BitCount(bitsB ^ QrTables.VersionWords[version]));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = version;
            }
        }

        return best;
    }

    public static Decoded? Decode(bool[] grid, int size)
    {
        if (size < 21 || size > 177 || (size - 17) % 4 != 0) return null;
        var version = (size - 17) / 4;

        var format = ReadFormat(grid, size);
        if (format is null) return null;
        var levelBits = format.Value >> 3;
        var mask = format.Value & 7;
        var level = QrTables.LevelFromFormatBits[levelBits];

        var isFunction = FunctionPatterns(version, size);
        var rawCodewords = QrTables.RawDataModules(version) / 8;
        var codewords = new int[rawCodewords];
        var bit = 0;
        for (var right = size - 1; right >= 1 && bit < rawCodewords * 8; right -= 2)
        {
            if (right == 6) right = 5; // skip the vertical timing pattern
            var upward = ((right + 1) & 2) == 0;
            for (var vert = 0; vert < size; vert++)
            {
                var y = upward ? size - 1 - vert : vert;
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    if (isFunction[y * size + x] || bit >= rawCodewords * 8) continue;
                    var dark = grid[y * size + x] ^ QrTables.MaskInverts(mask, x, y);
                    if (dark) codewords[bit >> 3] |= 0x80 >> (bit & 7);
                    bit++;
                }
            }
        }

        var lvl = (int)level;
        var numBlocks = QrTables.Blocks(lvl, version);
        var eccLen = QrTables.EccPerBlock(lvl, version);
        var numShortBlocks = numBlocks - rawCodewords % numBlocks;
        var shortDataLen = rawCodewords / numBlocks - eccLen;
        var eccStart = shortDataLen * numBlocks + (numBlocks - numShortBlocks);

        var data = new List<byte>(rawCodewords);
        var corrected = 0;
        for (var j = 0; j < numBlocks; j++)
        {
            var dataLen = shortDataLen + (j < numShortBlocks ? 0 : 1);
            var block = new int[dataLen + eccLen];
            for (var t = 0; t < shortDataLen; t++) block[t] = codewords[t * numBlocks + j];
            if (j >= numShortBlocks) block[shortDataLen] = codewords[shortDataLen * numBlocks + j - numShortBlocks];
            for (var e = 0; e < eccLen; e++) block[dataLen + e] = codewords[eccStart + e * numBlocks + j];

            var fixedCount = ReedSolomonDecoder.Decode(GaloisField.QrCode, block, eccLen);
            if (fixedCount < 0) return null;
            corrected += fixedCount;
            for (var t = 0; t < dataLen; t++) data.Add((byte)block[t]);
        }

        return new Decoded(version, level, data.ToArray(), corrected);
    }

    /// <summary>The 5 format data bits (level and mask), from whichever copy decodes with fewer bit errors.</summary>
    private static int? ReadFormat(bool[] grid, int size)
    {
        bool Get(int x, int y) => grid[y * size + x];

        int first = 0, second = 0;
        for (var i = 0; i <= 5; i++) if (Get(8, i)) first |= 1 << i;
        if (Get(8, 7)) first |= 1 << 6;
        if (Get(8, 8)) first |= 1 << 7;
        if (Get(7, 8)) first |= 1 << 8;
        for (var i = 9; i < 15; i++) if (Get(14 - i, 8)) first |= 1 << i;

        for (var i = 0; i < 8; i++) if (Get(size - 1 - i, 8)) second |= 1 << i;
        for (var i = 8; i < 15; i++) if (Get(8, size - 15 + i)) second |= 1 << i;

        first ^= 0x5412;
        second ^= 0x5412;
        int? best = null;
        var bestDistance = 4; // up to 3 bit errors are correctable (minimum distance 7)
        for (var data = 0; data < 32; data++)
        {
            var d = Math.Min(QrTables.BitCount(first ^ QrTables.FormatWords[data]), QrTables.BitCount(second ^ QrTables.FormatWords[data]));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = data;
            }
        }

        return best;
    }

    /// <summary>Marks finder patterns with separators, timing, alignment, format and version areas.</summary>
    private static bool[] FunctionPatterns(int version, int size)
    {
        var f = new bool[size * size];
        void Mark(int x, int y)
        {
            if (x >= 0 && x < size && y >= 0 && y < size) f[y * size + x] = true;
        }

        for (var i = 0; i < size; i++)
        {
            Mark(6, i);
            Mark(i, 6);
        }

        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
        {
            for (var dy = -4; dy <= 4; dy++)
            {
                for (var dx = -4; dx <= 4; dx++) Mark(cx + dx, cy + dy);
            }
        }

        var positions = QrTables.AlignmentPositions(version);
        var n = positions.Length;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++) Mark(positions[i] + dx, positions[j] + dy);
                }
            }
        }

        for (var i = 0; i <= 8; i++)
        {
            Mark(8, i);
            Mark(i, 8);
        }

        for (var i = 0; i < 8; i++) Mark(size - 1 - i, 8);
        for (var i = 0; i < 8; i++) Mark(8, size - 1 - i);

        if (version >= 7)
        {
            for (var i = 0; i < 18; i++)
            {
                int a = size - 11 + i % 3, b = i / 3;
                Mark(a, b);
                Mark(b, a);
            }
        }

        return f;
    }
}
