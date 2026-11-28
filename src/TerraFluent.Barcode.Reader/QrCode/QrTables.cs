namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>QR code model 2 structure tables (ISO/IEC 18004).</summary>
internal static class QrTables
{
    // Indexed [level L/M/Q/H][version]; index 0 is unused. ISO/IEC 18004 Table 9.
    private static readonly int[][] EccCodewordsPerBlock =
    {
        new[] { -1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new[] { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
        new[] { -1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new[] { -1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
    };

    private static readonly int[][] ErrorCorrectionBlocks =
    {
        new[] { -1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
        new[] { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
        new[] { -1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
        new[] { -1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 },
    };

    /// <summary>Level (L, M, Q, H as 0-3) for each 2-bit format-information code (Table 12).</summary>
    public static readonly QrErrorCorrectionLevel[] LevelFromFormatBits =
    {
        QrErrorCorrectionLevel.M, QrErrorCorrectionLevel.L, QrErrorCorrectionLevel.H, QrErrorCorrectionLevel.Q,
    };

    /// <summary>The 32 valid format-information words (before the 0x5412 mask), indexed by their 5 data bits.</summary>
    public static readonly int[] FormatWords = BuildFormatWords();

    /// <summary>The valid version-information words for versions 7-40, indexed by version.</summary>
    public static readonly int[] VersionWords = BuildVersionWords();

    public static int EccPerBlock(int level, int version) => EccCodewordsPerBlock[level][version];

    public static int Blocks(int level, int version) => ErrorCorrectionBlocks[level][version];

    /// <summary>Modules available for data and error correction (everything except function patterns).</summary>
    public static int RawDataModules(int version)
    {
        var result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            var numAlign = version / 7 + 2;
            result -= (25 * numAlign - 10) * numAlign - 55;
            if (version >= 7) result -= 36;
        }

        return result;
    }

    public static int[] AlignmentPositions(int version)
    {
        if (version == 1) return Array.Empty<int>();
        var numAlign = version / 7 + 2;
        var step = version == 32 ? 26 : (version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2) * 2;
        var result = new int[numAlign];
        result[0] = 6;
        for (int i = numAlign - 1, pos = version * 4 + 10; i >= 1; i--, pos -= step) result[i] = pos;
        return result;
    }

    /// <summary>Whether mask pattern <paramref name="mask"/> inverts the module in column <paramref name="x"/>, row <paramref name="y"/>.</summary>
    public static bool MaskInverts(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    public static int BitCount(int value)
    {
        var count = 0;
        for (; value != 0; value &= value - 1) count++;
        return count;
    }

    private static int[] BuildFormatWords()
    {
        var words = new int[32];
        for (var data = 0; data < 32; data++)
        {
            var rem = data;
            for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            words[data] = data << 10 | rem;
        }

        return words;
    }

    private static int[] BuildVersionWords()
    {
        var words = new int[41];
        for (var version = 7; version <= 40; version++)
        {
            var rem = version;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            words[version] = version << 12 | rem;
        }

        return words;
    }
}
