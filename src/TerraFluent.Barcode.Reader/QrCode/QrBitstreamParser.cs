using System.Text;
using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>Parses the data codewords of a QR code into text (ISO/IEC 18004 section 7.4).</summary>
internal static class QrBitstreamParser
{
    private const string Alphanumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    private static readonly int[] NumericBits = { 10, 12, 14 };
    private static readonly int[] AlphanumericBits = { 9, 11, 13 };
    private static readonly int[] ByteBits = { 8, 16, 16 };
    private static readonly int[] KanjiBits = { 8, 10, 12 };

    internal sealed class Parsed
    {
        public Parsed(string text, byte[] bytes, string symbologyIdentifier, bool isGs1)
        {
            Text = text;
            Bytes = bytes;
            SymbologyIdentifier = symbologyIdentifier;
            IsGs1 = isGs1;
        }

        public string Text { get; }
        public byte[] Bytes { get; }
        public string SymbologyIdentifier { get; }
        public bool IsGs1 { get; }
    }

    public static Parsed? Parse(byte[] data, int version)
    {
        var range = version <= 9 ? 0 : version <= 26 ? 1 : 2;
        var reader = new BitReader(data);
        using var text = new TextDecoder();
        bool fnc1First = false, fnc1Second = false;

        try
        {
            while (reader.Available >= 4)
            {
                var mode = reader.Read(4);
                switch (mode)
                {
                    case 0: // terminator
                        return Finish();
                    case 1:
                        if (!ReadNumeric(reader, reader.Read(NumericBits[range]), text)) return null;
                        break;
                    case 2:
                        if (!ReadAlphanumeric(reader, reader.Read(AlphanumericBits[range]), text, fnc1First || fnc1Second)) return null;
                        break;
                    case 4:
                        var count = reader.Read(ByteBits[range]);
                        if (count * 8 > reader.Available) return null;
                        for (var i = 0; i < count; i++) text.AppendByte((byte)reader.Read(8));
                        break;
                    case 8:
                        if (!ReadKanji(reader, reader.Read(KanjiBits[range]), text)) return null;
                        break;
                    case 7:
                        var eci = ReadEciDesignator(reader);
                        if (eci < 0) return null;
                        text.SetEci(eci);
                        break;
                    case 3: // structured append: symbol position, total and parity; this symbol is read on its own
                        reader.Read(16);
                        break;
                    case 5:
                        fnc1First = true;
                        break;
                    case 9:
                        fnc1Second = true;
                        reader.Read(8); // application indicator
                        break;
                    default:
                        return null;
                }
            }
        }
        catch (InvalidOperationException)
        {
            return null; // a count field ran past the end of the data
        }

        return Finish();

        Parsed Finish()
        {
            var modifier = fnc1First ? (text.SawEci ? 4 : 3) : fnc1Second ? (text.SawEci ? 6 : 5) : (text.SawEci ? 2 : 1);
            return new Parsed(text.Text(), text.Bytes(), "]Q" + modifier, fnc1First);
        }
    }

    internal static bool ReadNumeric(BitReader reader, int count, TextDecoder text)
    {
        while (count >= 3)
        {
            var v = reader.Read(10);
            if (v >= 1000) return false;
            Digits(text, v, 3);
            count -= 3;
        }

        if (count == 2)
        {
            var v = reader.Read(7);
            if (v >= 100) return false;
            Digits(text, v, 2);
        }
        else if (count == 1)
        {
            var v = reader.Read(4);
            if (v >= 10) return false;
            Digits(text, v, 1);
        }

        return true;
    }

    private static void Digits(TextDecoder text, int value, int digits)
    {
        for (var d = digits - 1; d >= 0; d--)
        {
            var divisor = d == 2 ? 100 : d == 1 ? 10 : 1;
            text.AppendAscii((char)('0' + value / divisor % 10));
        }
    }

    internal static bool ReadAlphanumeric(BitReader reader, int count, TextDecoder text, bool gs1)
    {
        var chars = new StringBuilder(count);
        while (count >= 2)
        {
            var v = reader.Read(11);
            if (v >= 45 * 45) return false;
            chars.Append(Alphanumeric[v / 45]).Append(Alphanumeric[v % 45]);
            count -= 2;
        }

        if (count == 1)
        {
            var v = reader.Read(6);
            if (v >= 45) return false;
            chars.Append(Alphanumeric[v]);
        }

        // In FNC1 mode, % stands for the GS separator and %% for a literal percent sign.
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (gs1 && c == '%')
            {
                if (i + 1 < chars.Length && chars[i + 1] == '%')
                {
                    i++;
                }
                else
                {
                    c = '\u001D';
                }
            }

            text.AppendAscii(c);
        }

        return true;
    }

    internal static bool ReadKanji(BitReader reader, int count, TextDecoder text)
    {
        var bytes = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            var v = reader.Read(13);
            var assembled = (v / 0xC0) << 8 | (v % 0xC0);
            assembled += assembled < 0x1F00 ? 0x8140 : 0xC140;
            bytes[i * 2] = (byte)(assembled >> 8);
            bytes[i * 2 + 1] = (byte)assembled;
        }

        text.AppendWithEncoding(bytes, TextDecoder.ShiftJis);
        return true;
    }

    internal static int ReadEciDesignator(BitReader reader)
    {
        var first = reader.Read(8);
        if ((first & 0x80) == 0) return first;
        if ((first & 0xC0) == 0x80) return ((first & 0x3F) << 8) | reader.Read(8);
        if ((first & 0xE0) == 0xC0) return ((first & 0x1F) << 16) | reader.Read(16);
        return -1;
    }
}
