using System.Numerics;
using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.Pdf417;

/// <summary>
/// Turns PDF417 data codewords into text (ISO/IEC 15438 section 5.4): text, byte and
/// numeric compaction, the byte shift, and ECI designators. A Macro PDF417 control block
/// ends the data.
/// </summary>
internal static class Pdf417HighLevelDecoder
{
    private const int TextLatch = 900;
    private const int ByteLatch = 901;
    private const int NumericLatch = 902;
    private const int ByteShift = 913;
    private const int MacroTerminator = 922;
    private const int MacroOptionalField = 923;
    private const int ByteLatchMultipleOf6 = 924;
    private const int EciUserDefined = 925;
    private const int EciGeneral = 926;
    private const int EciCharacterSet = 927;
    private const int MacroBlock = 928;

    private const string MixedChars = "0123456789&\r\t,:#-.$/+%*=^";
    private const string PunctChars = ";<>@[\\]_`~!\r\t,:\n-.$/\"|*()?{}'";

    private static readonly BigInteger NineHundred = new(900);

    internal sealed class Decoded
    {
        public Decoded(string text, byte[] bytes, bool sawEci)
        {
            Text = text;
            Bytes = bytes;
            SawEci = sawEci;
        }

        public string Text { get; }
        public byte[] Bytes { get; }
        public bool SawEci { get; }
    }

    private enum SubMode { Alpha, Lower, Mixed, Punct }

    /// <summary>Decodes the data codewords after the length descriptor, or returns <c>null</c> if they are malformed.</summary>
    public static Decoded? Decode(IReadOnlyList<int> data)
    {
        using var text = new TextDecoder();
        var pos = 0;
        var mode = TextLatch;
        var sub = SubMode.Alpha;
        while (pos < data.Count)
        {
            var cw = data[pos];
            if (cw >= 900)
            {
                pos++;
                switch (cw)
                {
                    case TextLatch:
                        mode = TextLatch;
                        sub = SubMode.Alpha;
                        continue;
                    case ByteLatch:
                    case ByteLatchMultipleOf6:
                        pos = Bytes(data, pos, cw == ByteLatchMultipleOf6, text);
                        mode = cw;
                        continue;
                    case NumericLatch:
                        if (!Numeric(data, ref pos, text)) return null;
                        mode = NumericLatch;
                        continue;
                    case ByteShift:
                        if (pos >= data.Count || data[pos] >= 900) return null;
                        text.AppendByte((byte)data[pos++]);
                        continue;
                    case EciCharacterSet:
                        if (pos >= data.Count || data[pos] >= 900) return null;
                        text.SetEci(data[pos++]);
                        continue;
                    case EciGeneral:
                        if (pos + 1 >= data.Count) return null;
                        pos += 2; // general-purpose ECI: no character set to switch to
                        continue;
                    case EciUserDefined:
                        if (pos >= data.Count) return null;
                        pos++;
                        continue;
                    case MacroBlock:
                    case MacroOptionalField:
                    case MacroTerminator:
                        pos = data.Count; // the Macro PDF417 control block is not part of the message
                        continue;
                    default:
                        return null; // reserved codewords
                }
            }

            // A data codeword continues the current mode.
            switch (mode)
            {
                case TextLatch:
                    var end = pos;
                    while (end < data.Count && data[end] < 900) end++;
                    Text(data, pos, end, ref sub, text);
                    pos = end; // a byte shift that follows returns to the same sub-mode
                    break;
                case NumericLatch:
                    if (!Numeric(data, ref pos, text)) return null;
                    break;
                default:
                    pos = Bytes(data, pos, mode == ByteLatchMultipleOf6, text);
                    break;
            }
        }

        return new Decoded(text.Text(), text.Bytes(), text.SawEci);
    }

    private static void Text(IReadOnlyList<int> data, int from, int end, ref SubMode sub, TextDecoder text)
    {
        var values = new int[(end - from) * 2];
        for (var i = from; i < end; i++)
        {
            values[(i - from) * 2] = data[i] / 30;
            values[(i - from) * 2 + 1] = data[i] % 30;
        }

        SubMode? shift = null; // a one-character shift to Punct or Alpha
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            var current = shift ?? sub;
            shift = null;
            switch (current)
            {
                case SubMode.Alpha:
                    if (v < 26) text.AppendAscii((char)('A' + v));
                    else if (v == 26) text.AppendAscii(' ');
                    else if (v == 27) sub = SubMode.Lower;
                    else if (v == 28) sub = SubMode.Mixed;
                    else shift = SubMode.Punct;
                    break;
                case SubMode.Lower:
                    if (v < 26) text.AppendAscii((char)('a' + v));
                    else if (v == 26) text.AppendAscii(' ');
                    else if (v == 27) shift = SubMode.Alpha;
                    else if (v == 28) sub = SubMode.Mixed;
                    else shift = SubMode.Punct;
                    break;
                case SubMode.Mixed:
                    if (v < 25) text.AppendAscii(MixedChars[v]);
                    else if (v == 25) sub = SubMode.Punct;
                    else if (v == 26) text.AppendAscii(' ');
                    else if (v == 27) sub = SubMode.Lower;
                    else if (v == 28) sub = SubMode.Alpha;
                    else shift = SubMode.Punct;
                    break;
                default:
                    if (v < 29) text.AppendAscii(PunctChars[v]);
                    else if (current == sub) sub = SubMode.Alpha; // a latch back to Alpha; a shifted 29 is padding
                    break;
            }
        }
    }

    /// <summary>
    /// Byte compaction from <paramref name="pos"/> to the next latch: groups of five codewords
    /// hold six bytes. After latch 901 the last one to five codewords are single bytes.
    /// </summary>
    private static int Bytes(IReadOnlyList<int> data, int pos, bool multipleOf6, TextDecoder text)
    {
        var end = pos;
        while (end < data.Count && data[end] < 900) end++;
        var count = end - pos;
        var singles = multipleOf6 ? count % 5 : (count == 0 ? 0 : (count - 1) % 5 + 1);
        var groupsEnd = end - singles;
        for (; pos + 5 <= groupsEnd; pos += 5)
        {
            long value = 0;
            for (var j = 0; j < 5; j++) value = value * 900 + data[pos + j];
            for (var j = 5; j >= 0; j--) text.AppendByte((byte)(value >> (8 * j)));
        }

        for (; pos < end; pos++) text.AppendByte((byte)data[pos]);
        return end;
    }

    /// <summary>Numeric compaction: groups of up to 15 codewords are a base-900 number with a leading 1.</summary>
    private static bool Numeric(IReadOnlyList<int> data, ref int pos, TextDecoder text)
    {
        while (pos < data.Count && data[pos] < 900)
        {
            var groupEnd = pos;
            while (groupEnd < data.Count && groupEnd - pos < 15 && data[groupEnd] < 900) groupEnd++;
            var value = BigInteger.Zero;
            for (var i = pos; i < groupEnd; i++) value = value * NineHundred + data[i];
            var digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (digits.Length < 2 || digits[0] != '1') return false;
            for (var i = 1; i < digits.Length; i++) text.AppendAscii(digits[i]);
            pos = groupEnd;
        }

        return true;
    }
}
