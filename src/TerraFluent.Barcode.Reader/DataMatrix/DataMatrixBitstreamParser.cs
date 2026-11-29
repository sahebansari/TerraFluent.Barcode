using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.DataMatrix;

/// <summary>
/// Decodes Data Matrix data codewords (ISO/IEC 16022 section 5.2): ASCII, C40, Text,
/// ANSI X12, EDIFACT and Base 256 encodation, upper shift, FNC1, ECI, macros and
/// structured append.
/// </summary>
internal static class DataMatrixBitstreamParser
{
    private const string C40Shift2 = "!\"#$%&'()*+,-./:;<=>?@[\\]^_";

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

    private enum Mode { Ascii, C40, Text, X12, Edifact, Base256 }

    public static Parsed? Parse(byte[] data)
    {
        using var text = new TextDecoder();
        var gs1 = false;
        var trailer = string.Empty;
        var mode = Mode.Ascii;
        var upperShift = false;
        var shift = 0; // C40 and Text: 0 = basic set, 1-3 = the shift set for the next value
        var pos = 0;

        void Emit(int c)
        {
            if (upperShift)
            {
                c += 128;
                upperShift = false;
            }

            text.AppendByte((byte)c);
        }

        while (pos < data.Length)
        {
            switch (mode)
            {
                case Mode.Ascii:
                {
                    var cw = data[pos++];
                    switch (cw)
                    {
                        case 0:
                            return null;
                        case <= 128:
                            Emit(cw - 1);
                            break;
                        case 129: // pad: end of data
                            pos = data.Length;
                            break;
                        case <= 229:
                            var pair = cw - 130;
                            Emit('0' + pair / 10);
                            Emit('0' + pair % 10);
                            break;
                        case 230: mode = Mode.C40; break;
                        case 231: mode = Mode.Base256; break;
                        case 232:
                            if (pos == 1) gs1 = true;
                            else text.AppendByte(0x1D);
                            break;
                        case 233: pos += 3; break; // structured append: position, file identification
                        case 234: break; // reader programming
                        case 235: upperShift = true; break;
                        case 236:
                        case 237:
                            foreach (var c in "[)>\u001E" + (cw == 236 ? "05" : "06") + "\u001D") text.AppendAscii(c);
                            trailer = "\u001E\u0004";
                            break;
                        case 238: mode = Mode.X12; break;
                        case 239: mode = Mode.Text; break;
                        case 240: mode = Mode.Edifact; break;
                        case 241:
                            var eci = ReadEci(data, ref pos);
                            if (eci < 0) return null;
                            text.SetEci(eci);
                            break;
                        default:
                            return null; // 242-255 are not used
                    }

                    break;
                }

                case Mode.C40:
                case Mode.Text:
                case Mode.X12:
                {
                    // Two codewords hold three values; 254 returns to ASCII, and so does the end of data.
                    if (pos + 1 >= data.Length || data[pos] == 254)
                    {
                        if (pos < data.Length && data[pos] == 254) pos++;
                        mode = Mode.Ascii;
                        break;
                    }

                    var v = (data[pos] << 8) + data[pos + 1] - 1;
                    pos += 2;
                    var values = new[] { v / 1600, v / 40 % 40, v % 40 };
                    if (mode == Mode.X12)
                    {
                        foreach (var value in values)
                        {
                            var c = value switch { 0 => '\r', 1 => '*', 2 => '>', 3 => ' ', < 14 => (char)('0' + value - 4), < 40 => (char)('A' + value - 14), _ => '\0' };
                            if (c == '\0') return null;
                            text.AppendAscii(c);
                        }
                    }
                    else if (!C40Values(values, mode == Mode.Text, ref shift, Emit, ref upperShift, text))
                    {
                        return null;
                    }

                    break;
                }

                case Mode.Edifact:
                {
                    // Four 6-bit values in three codewords; 011111 returns to ASCII at the next
                    // codeword boundary. With fewer than three codewords left, the rest is ASCII.
                    if (data.Length - pos < 3)
                    {
                        mode = Mode.Ascii;
                        break;
                    }

                    var packed = (data[pos] << 16) | (data[pos + 1] << 8) | data[pos + 2];
                    var consumed = 3;
                    for (var i = 0; i < 4; i++)
                    {
                        var value = (packed >> (18 - 6 * i)) & 0x3F;
                        if (value == 0x1F)
                        {
                            mode = Mode.Ascii;
                            consumed = (6 * (i + 1) + 7) / 8;
                            break;
                        }

                        text.AppendAscii((char)((value & 0x20) == 0 ? value | 0x40 : value));
                    }

                    pos += consumed;
                    break;
                }

                case Mode.Base256:
                {
                    var first = Unrandomize(data[pos], pos + 1);
                    pos++;
                    int length;
                    if (first == 0)
                    {
                        length = data.Length - pos;
                    }
                    else if (first < 250)
                    {
                        length = first;
                    }
                    else
                    {
                        if (pos >= data.Length) return null;
                        length = 250 * (first - 249) + Unrandomize(data[pos], pos + 1);
                        pos++;
                    }

                    if (pos + length > data.Length) return null;
                    for (var i = 0; i < length; i++, pos++) text.AppendByte((byte)Unrandomize(data[pos], pos + 1));
                    mode = Mode.Ascii;
                    break;
                }
            }
        }

        foreach (var c in trailer) text.AppendAscii(c);
        var modifier = gs1 ? (text.SawEci ? 5 : 2) : (text.SawEci ? 4 : 1);
        return new Parsed(text.Text(), text.Bytes(), "]d" + modifier, gs1);
    }

    private static bool C40Values(int[] values, bool isText, ref int shift, Action<int> emit, ref bool upperShift, TextDecoder text)
    {
        foreach (var value in values)
        {
            switch (shift)
            {
                case 0:
                    if (value < 3)
                    {
                        shift = value + 1;
                    }
                    else if (value == 3)
                    {
                        emit(' ');
                    }
                    else if (value < 14)
                    {
                        emit('0' + value - 4);
                    }
                    else if (value < 40)
                    {
                        emit((isText ? 'a' : 'A') + value - 14);
                    }
                    else
                    {
                        return false;
                    }

                    continue;
                case 1:
                    emit(value); // ASCII 0-31
                    break;
                case 2:
                    if (value < C40Shift2.Length)
                    {
                        emit(C40Shift2[value]);
                    }
                    else if (value == 27)
                    {
                        text.AppendByte(0x1D); // FNC1
                    }
                    else if (value == 30)
                    {
                        upperShift = true;
                    }
                    else
                    {
                        return false;
                    }

                    break;
                default:
                    // Shift 3: C40 has ` a-z { | } ~ DEL; Text has ` A-Z { | } ~ DEL.
                    if (value >= 32) return false;
                    emit(isText && value is > 0 and < 27 ? 'A' + value - 1 : 96 + value);
                    break;
            }

            shift = 0;
        }

        return true;
    }

    private static int Unrandomize(int codeword, int position)
    {
        var pseudo = 149 * position % 255 + 1;
        var value = codeword - pseudo;
        return value >= 0 ? value : value + 256;
    }

    private static int ReadEci(byte[] data, ref int pos)
    {
        if (pos >= data.Length) return -1;
        int c1 = data[pos++];
        if (c1 <= 127) return c1 - 1;
        if (pos >= data.Length) return -1;
        int c2 = data[pos++];
        if (c1 <= 191) return (c1 - 128) * 254 + c2 - 1 + 127;
        if (pos >= data.Length) return -1;
        int c3 = data[pos++];
        return (c1 - 192) * 64516 + (c2 - 1) * 254 + c3 - 1 + 16383;
    }
}
