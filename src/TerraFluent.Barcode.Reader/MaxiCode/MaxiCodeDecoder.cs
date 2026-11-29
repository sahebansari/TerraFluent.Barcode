using System.Globalization;
using System.Text;
using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.MaxiCode;

/// <summary>
/// MaxiCode codewords to text (ISO/IEC 16023): Reed-Solomon correction of the primary message
/// and of the two interleaved halves of the secondary message, the mode, the structured
/// carrier message of modes 2 and 3, and code sets A to E with their shifts, latches and
/// numeric shift.
/// </summary>
internal static class MaxiCodeDecoder
{
    internal sealed class Decoded
    {
        public Decoded(string text, byte[] bytes, string symbologyIdentifier, int errorsCorrected)
        {
            Text = text;
            Bytes = bytes;
            SymbologyIdentifier = symbologyIdentifier;
            ErrorsCorrected = errorsCorrected;
        }

        public string Text { get; }
        public byte[] Bytes { get; }
        public string SymbologyIdentifier { get; }
        public int ErrorsCorrected { get; }
    }

    private const int Ns = -1, Pad = -2, Eci = -3, Latch = -10, Shift = -20, Shift2A = -31, Shift3A = -32, Lock = -40;

    private const char Fs = '\u001C', Gs = '\u001D', Rs = '\u001E';

    // Code sets A to E (ISO/IEC 16023 Table 1): a character, or a function as a negative number
    // (latch or shift plus the target set, so Latch - 1 is latch B and Shift - 2 is shift C).
    private static readonly int[][] Sets = BuildSets();

    public static Decoded? Decode(int[] codewords)
    {
        var field = GaloisField.Aztec6;
        var primary = new int[20];
        Array.Copy(codewords, primary, 20);
        var corrected = ReedSolomonDecoder.Decode(field, primary, 10);
        if (corrected < 0) return null;

        var mode = primary[0] & 0x0F;
        if (mode is < 2 or > 6) return null;
        var enhanced = mode == 5;
        var (dataLength, eccLength) = enhanced ? (34, 28) : (42, 20);

        var data = new int[(dataLength * 2) + 10];
        for (var i = 0; i < 10; i++) data[i] = primary[i];
        foreach (var half in new[] { 0, 1 })
        {
            var block = new int[dataLength + eccLength];
            for (var i = 0; i < block.Length; i++) block[i] = codewords[20 + half + 2 * i];
            var fixedCount = ReedSolomonDecoder.Decode(field, block, eccLength);
            if (fixedCount < 0) return null;
            corrected += fixedCount;
            for (var i = 0; i < dataLength; i++) data[10 + half + 2 * i] = block[i];
        }

        string text;
        bool eci;
        string identifier;
        if (mode is 2 or 3)
        {
            var (message, sawEci) = Message(data, 10, 84);
            var carrier = Carrier(data, mode);
            if (carrier is null) return null;

            // A message in the ISO/IEC 15434 format keeps its header first: "[)>" RS "01" GS and a two-digit year.
            var header = "[)>" + Rs + "01" + Gs;
            text = message.StartsWith(header, StringComparison.Ordinal) && message.Length >= header.Length + 2
                ? message.Substring(0, header.Length + 2) + carrier + message.Substring(header.Length + 2)
                : carrier + message;
            eci = sawEci;
            identifier = eci ? "]U3" : "]U1";
        }
        else
        {
            var (message, sawEci) = Message(Concat(data, 1, 9, 10, enhanced ? 68 : 84), 0, enhanced ? 77 : 93);
            text = message;
            eci = sawEci;
            identifier = eci ? "]U2" : "]U0";
        }

        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++) bytes[i] = (byte)text[i];
        return new Decoded(text, bytes, identifier, corrected);
    }

    private static int[] Concat(int[] data, int firstStart, int firstLength, int secondStart, int secondLength)
    {
        var result = new int[firstLength + secondLength];
        Array.Copy(data, firstStart, result, 0, firstLength);
        Array.Copy(data, secondStart, result, firstLength, secondLength);
        return result;
    }

    /// <summary>The structured carrier message of modes 2 and 3: postal code, country code and class of service, each followed by GS.</summary>
    private static string? Carrier(int[] d, int mode)
    {
        string postcode;
        if (mode == 2)
        {
            var value = ((d[0] >> 4) & 0x03) | (d[1] << 2) | (d[2] << 8) | (d[3] << 14) | (d[4] << 20) | ((d[5] & 0x0F) << 26);
            var length = ((d[5] >> 4) & 0x03) | ((d[6] & 0x0F) << 2);
            if (length < 1 || length > 9) return null;
            postcode = value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0');
            if (postcode.Length > length) return null;
        }
        else
        {
            var codes = new int[6];
            codes[5] = ((d[0] >> 4) & 0x03) | ((d[1] & 0x0F) << 2);
            codes[4] = ((d[1] >> 4) & 0x03) | ((d[2] & 0x0F) << 2);
            codes[3] = ((d[2] >> 4) & 0x03) | ((d[3] & 0x0F) << 2);
            codes[2] = ((d[3] >> 4) & 0x03) | ((d[4] & 0x0F) << 2);
            codes[1] = ((d[4] >> 4) & 0x03) | ((d[5] & 0x0F) << 2);
            codes[0] = ((d[5] >> 4) & 0x03) | ((d[6] & 0x0F) << 2);
            var chars = new StringBuilder(6);
            foreach (var code in codes)
            {
                var c = Sets[0][code];
                if (c < 0) return null;
                chars.Append((char)c);
            }

            postcode = chars.ToString(); // space-padded to six characters
        }

        var country = ((d[6] >> 4) & 0x03) | (d[7] << 2) | ((d[8] & 0x03) << 8);
        var service = ((d[8] >> 2) & 0x0F) | (d[9] << 4);
        return postcode + Gs + country.ToString("D3", CultureInfo.InvariantCulture) + Gs + service.ToString("D3", CultureInfo.InvariantCulture) + Gs;
    }

    /// <summary>Codewords to text, from set A; whether an ECI was seen.</summary>
    private static (string Text, bool Eci) Message(int[] words, int start, int count)
    {
        var text = new StringBuilder(count);
        int set = 0, shiftSet = 0, shifted = 0;
        var sawEci = false;
        var end = start + count;
        for (var i = start; i < end; i++)
        {
            var value = Sets[shifted > 0 ? shiftSet : set][words[i]];
            if (shifted > 0) shifted--;
            if (value >= 0)
            {
                text.Append((char)value);
                continue;
            }

            switch (value)
            {
                case Pad:
                    break;
                case Ns:
                    if (i + 5 < end)
                    {
                        var n = (words[i + 1] << 24) | (words[i + 2] << 18) | (words[i + 3] << 12) | (words[i + 4] << 6) | words[i + 5];
                        text.Append(n.ToString("D9", CultureInfo.InvariantCulture));
                        i += 5;
                    }

                    break;
                case Eci:
                    // The designator: one to four codewords, by the leading bits of the first. Its character set is not applied.
                    sawEci = true;
                    if (i + 1 < end)
                    {
                        var first = words[++i];
                        var extra = (first & 0x20) == 0 ? 0 : (first & 0x10) == 0 ? 1 : (first & 0x08) == 0 ? 2 : 3;
                        i = Math.Min(end - 1, i + extra);
                    }

                    break;
                case Shift2A:
                case Shift3A:
                    shiftSet = 0;
                    shifted = value == Shift2A ? 2 : 3;
                    break;
                default:
                    if (value <= Lock) set = Lock - value;
                    else if (value <= Shift)
                    {
                        shiftSet = Shift - value;
                        shifted = 1;
                    }
                    else set = Latch - value;

                    break;
            }
        }

        return (text.ToString(), sawEci);
    }

    private static int[][] BuildSets()
    {
        var sets = new int[5][];
        for (var s = 0; s < 5; s++)
        {
            sets[s] = new int[64];
            for (var i = 0; i < 64; i++) sets[s][i] = Pad;
        }

        void Put(int set, int code, string chars)
        {
            for (var i = 0; i < chars.Length; i++) sets[set][code + i] = chars[i];
        }

        string Range(int first, int last)
        {
            var chars = new char[last - first + 1];
            for (var i = 0; i < chars.Length; i++) chars[i] = (char)(first + i);
            return new string(chars);
        }

        // Set A.
        Put(0, 0, "\r" + Range('A', 'Z'));
        Put(0, 28, "\u001C\u001D\u001E");
        Put(0, 32, " ");
        Put(0, 34, "\"#$%&'()*+,-./" + Range('0', '9') + ":");
        sets[0][59] = Shift - 1;
        sets[0][60] = Shift - 2;
        sets[0][61] = Shift - 3;
        sets[0][62] = Shift - 4;
        sets[0][63] = Latch - 1;

        // Set B.
        Put(1, 0, "`" + Range('a', 'z'));
        Put(1, 28, "\u001C\u001D\u001E");
        Put(1, 32, "{");
        Put(1, 34, "}~\u007F;<=>?[\\]^_ ,./:@!|");
        sets[1][56] = Shift2A;
        sets[1][57] = Shift3A;
        sets[1][59] = Shift - 0;
        sets[1][60] = Shift - 2;
        sets[1][61] = Shift - 3;
        sets[1][62] = Shift - 4;
        sets[1][63] = Latch - 0;

        // Sets C, D and E.
        Put(2, 0, Range(0xC0, 0xDA));
        Put(2, 28, "\u001C\u001D\u001E");
        Put(2, 32, Range(0xDB, 0xDF) + "ª¬±²³µ¹º¼½¾" + Range(0x80, 0x89));
        Put(3, 0, Range(0xE0, 0xFA));
        Put(3, 28, "\u001C\u001D\u001E");
        Put(3, 32, Range(0xFB, 0xFF) + "¡¨«¯°´·¸»¿" + Range(0x8A, 0x94));
        Put(4, 0, Range(0x00, 0x1A));
        Put(4, 30, "\u001B");
        Put(4, 32, "\u001C\u001D\u001E\u001F\u009F ¢£¤¥¦§©­®¶");
        Put(4, 48, Range(0x95, 0x9E));
        for (var s = 2; s < 5; s++)
        {
            sets[s][58] = Latch - 0;
            sets[s][59] = ' ';
            sets[s][60] = s == 2 ? Lock - 2 : Shift - 2;
            sets[s][61] = s == 3 ? Lock - 3 : Shift - 3;
            sets[s][62] = s == 4 ? Lock - 4 : Shift - 4;
            sets[s][63] = Latch - 1;
        }

        for (var s = 0; s < 5; s++)
        {
            sets[s][27] = Eci;
            sets[s][31] = Ns;
        }

        return sets;
    }
}
