using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.Aztec;

/// <summary>
/// Decodes the Aztec bit stream (ISO/IEC 24778 section 7.3): the Upper, Lower, Mixed,
/// Punctuation and Digit modes with their latches and shifts, Binary Shift, and FLG(n)
/// for FNC1 and ECI.
/// </summary>
internal static class AztecBitstreamParser
{
    private enum Mode { Upper, Lower, Mixed, Punct, Digit }

    private const string MixedTable = "\0 \u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\u000b\f\r\u001b\u001c\u001d\u001e\u001f@\\^_`|~\u007f";
    private const string PunctTable = "\0\r\0\0\0\0!\"#$%&'()*+,-./:;<=>?[]{}";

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

    public static Parsed? Parse(bool[] bits)
    {
        using var text = new TextDecoder();
        var pos = 0;
        var mode = Mode.Upper;
        Mode? shiftedFrom = null; // the mode to return to after a one-character shift
        var gs1 = false;
        var anything = false;

        int Read(int count)
        {
            var v = 0;
            for (var i = 0; i < count; i++) v = (v << 1) | (bits[pos++] ? 1 : 0);
            return v;
        }

        while (true)
        {
            var size = mode == Mode.Digit ? 4 : 5;
            if (pos + size > bits.Length) break;
            var code = Read(size);
            var current = mode;
            if (shiftedFrom is Mode back)
            {
                mode = back;
                shiftedFrom = null;
            }

            switch (current)
            {
                case Mode.Upper:
                case Mode.Lower:
                    if (code == 0) Shift(Mode.Punct);
                    else if (code == 1) Emit(' ');
                    else if (code < 28) Emit((char)((current == Mode.Upper ? 'A' : 'a') + code - 2));
                    else if (code == 28) { if (current == Mode.Upper) mode = Mode.Lower; else Shift(Mode.Upper); }
                    else if (code == 29) mode = Mode.Mixed;
                    else if (code == 30) mode = Mode.Digit;
                    else if (!BinaryShift()) return Finish();
                    break;

                case Mode.Mixed:
                    if (code == 0) Shift(Mode.Punct);
                    else if (code < 28) Emit(MixedTable[code]);
                    else if (code == 28) mode = Mode.Lower;
                    else if (code == 29) mode = Mode.Upper;
                    else if (code == 30) mode = Mode.Punct;
                    else if (!BinaryShift()) return Finish();
                    break;

                case Mode.Punct:
                    if (code == 0)
                    {
                        if (!Flag()) return null;
                    }
                    else if (code == 2) { Emit('\r'); Emit('\n'); }
                    else if (code == 3) { Emit('.'); Emit(' '); }
                    else if (code == 4) { Emit(','); Emit(' '); }
                    else if (code == 5) { Emit(':'); Emit(' '); }
                    else if (code == 31) mode = Mode.Upper;
                    else Emit(PunctTable[code]);
                    break;

                default: // Digit
                    if (code == 0) Shift(Mode.Punct);
                    else if (code == 1) Emit(' ');
                    else if (code < 12) Emit((char)('0' + code - 2));
                    else if (code == 12) Emit(',');
                    else if (code == 13) Emit('.');
                    else if (code == 14) mode = Mode.Upper;
                    else Shift(Mode.Upper);
                    break;
            }
        }

        return Finish();

        void Emit(char c)
        {
            anything = true;
            text.AppendAscii(c);
        }

        void Shift(Mode to)
        {
            shiftedFrom = mode;
            mode = to;
        }

        bool BinaryShift()
        {
            // Runs out of bits only in the padding at the end of the message.
            if (pos + 5 > bits.Length) return false;
            var length = Read(5);
            if (length == 0)
            {
                if (pos + 11 > bits.Length) return false;
                length = Read(11) + 31;
            }

            if (pos + 8 * length > bits.Length) return false;
            for (var i = 0; i < length; i++) text.AppendByte((byte)Read(8));
            anything = true;
            return true;
        }

        bool Flag()
        {
            if (pos + 3 > bits.Length) return false;
            var n = Read(3);
            if (n == 0)
            {
                // FNC1: GS1 data when it comes first, otherwise the GS separator.
                if (!anything) gs1 = true;
                else text.AppendByte(29);
                anything = true;
                return true;
            }

            if (n == 7 || pos + 4 * n > bits.Length) return false;
            var eci = 0;
            for (var i = 0; i < n; i++)
            {
                var digit = Read(4) - 2;
                if (digit < 0 || digit > 9) return false;
                eci = eci * 10 + digit;
            }

            text.SetEci(eci);
            return true;
        }

        Parsed Finish()
        {
            var modifier = (gs1 ? 1 : 0) + (text.SawEci ? 3 : 0);
            return new Parsed(text.Text(), text.Bytes(), "]z" + modifier.ToString(System.Globalization.CultureInfo.InvariantCulture), gs1);
        }
    }
}
