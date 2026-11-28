using System.Text;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>Code 39 (ISO/IEC 16388), with optional modulo 43 check character and Full ASCII.</summary>
internal sealed class Code39Decoder : ILinearDecoder
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    // 9-element patterns (bar, space, bar, ...), first element in the most significant bit; 1 = wide.
    private static readonly int[] Patterns =
    {
        0x034, 0x121, 0x061, 0x160, 0x031, 0x130, 0x070, 0x025, 0x124, 0x064,
        0x109, 0x049, 0x148, 0x019, 0x118, 0x058, 0x00D, 0x10C, 0x04C, 0x01C,
        0x103, 0x043, 0x142, 0x013, 0x112, 0x052, 0x007, 0x106, 0x046, 0x016,
        0x181, 0x0C1, 0x1C0, 0x091, 0x190, 0x0D0,
        0x085, 0x184, 0x0C4, 0x0A8, 0x0A2, 0x08A, 0x02A,
    };

    private const int StartStop = 0x094;

    private static readonly Dictionary<string, char> FullAscii = BuildFullAscii();

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        for (var i = from | 1; i + 9 + 10 < count; i += 2)
        {
            if (Runs.WidestN(runs, i, 9, 3, out var narrow) != StartStop) continue;
            if (runs[i - 1] < narrow * 5) continue; // quiet zone (10 narrow modules nominal)
            var match = DecodeFrom(runs, count, i, narrow, options);
            if (match is not null) return match;
        }

        return null;
    }

    private static LinearMatch? DecodeFrom(int[] runs, int count, int first, double narrow, BarcodeReaderOptions options)
    {
        var chars = new StringBuilder();
        var pos = first + 9;
        while (true)
        {
            // Inter-character gap, then the next character.
            if (pos + 10 >= count) return null;
            if (runs[pos] > narrow * 4) return null;
            pos++;
            var pattern = Runs.WidestN(runs, pos, 9, 3, out _);
            if (pattern < 0) return null;
            if (pattern == StartStop)
            {
                if (runs[pos + 9] < narrow * 5) return null;
                pos += 9;
                break;
            }

            var index = Array.IndexOf(Patterns, pattern);
            if (index < 0) return null;
            chars.Append(Alphabet[index]);
            pos += 9;
            if (chars.Length > 200) return null;
        }

        if (chars.Length == 0) return null;
        var text = chars.ToString();
        var modifier = 0;
        if (options.Code39Checksum)
        {
            if (text.Length < 2) return null;
            var sum = 0;
            for (var i = 0; i < text.Length - 1; i++) sum += Alphabet.IndexOf(text[i]);
            if (Alphabet[sum % 43] != text[text.Length - 1]) return null;
            text = text.Substring(0, text.Length - 1);
            modifier |= 3;
        }

        if (options.Code39FullAscii)
        {
            var decoded = DecodeFullAscii(text);
            if (decoded is not null)
            {
                text = decoded;
                modifier |= 4;
            }
        }

        return new LinearMatch(BarcodeType.Code39, text, "]A" + modifier, first, pos);
    }

    private static string? DecodeFullAscii(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '$' or '%' or '/' or '+')
            {
                if (i + 1 >= text.Length || !FullAscii.TryGetValue(text.Substring(i, 2), out var mapped)) return null;
                sb.Append(mapped);
                i++;
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static Dictionary<string, char> BuildFullAscii()
    {
        var map = new Dictionary<string, char>(StringComparer.Ordinal) { ["%U"] = '\0', ["%V"] = '@', ["%W"] = '`', ["%T"] = '\x7F', ["%X"] = '\x7F', ["%Y"] = '\x7F', ["%Z"] = '\x7F', ["/O"] = '/', ["/Z"] = ':' };
        for (var c = 1; c <= 26; c++) map["$" + (char)('A' + c - 1)] = (char)c;
        for (var c = 27; c <= 31; c++) map["%" + (char)('A' + c - 27)] = (char)c;
        const string punct = "!\"#$%&'()*+,";
        for (var i = 0; i < punct.Length; i++) map["/" + (char)('A' + i)] = punct[i];
        const string lowPunct = ";<=>?";
        for (var i = 0; i < lowPunct.Length; i++) map["%" + (char)('F' + i)] = lowPunct[i];
        const string brackets = "[\\]^_";
        for (var i = 0; i < brackets.Length; i++) map["%" + (char)('K' + i)] = brackets[i];
        for (var c = 'a'; c <= 'z'; c++) map["+" + (char)(c - 32)] = c;
        const string braces = "{|}~";
        for (var i = 0; i < braces.Length; i++) map["%" + (char)('P' + i)] = braces[i];
        return map;
    }
}
