using System.Globalization;
using System.Text;
using static TerraFluent.Barcode.Reader.Linear.DataBarCharacters;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// GS1 DataBar Expanded (ISO/IEC 24724), single row: pairs of 17-module data characters
/// around finder patterns, the first character a modulo 211 check character that also
/// gives the symbol's length. The 12-bit data characters hold a compressed GS1 element
/// string: an encodation method header (a leading GTIN, or a GTIN with a weight, price or
/// date in a fixed form), then general-purpose numeric, alphanumeric and ISO 646 data.
/// </summary>
internal sealed class DataBarExpandedDecoder : ILinearDecoder
{
    private const char Fnc1 = '\u001D';

    // ISO/IEC 24724 Table 12: 17-module characters, four bars and four spaces each.
    private static readonly Group[] Groups =
    {
        new(347, 12, 5, 7, 2, 87, 4, 0),
        new(1387, 10, 7, 5, 4, 52, 20, 348),
        new(2947, 8, 9, 4, 5, 30, 52, 1388),
        new(3987, 6, 11, 3, 6, 10, 104, 2948),
        new(4191, 4, 13, 1, 8, 1, 204, 3988),
    };

    // ISO/IEC 24724 Table 13: finder patterns A to F.
    private static readonly int[][] Finders =
    {
        new[] { 1, 8, 4, 1, 1 },
        new[] { 3, 6, 4, 1, 1 },
        new[] { 3, 4, 6, 1, 1 },
        new[] { 3, 2, 8, 1, 1 },
        new[] { 2, 6, 5, 1, 1 },
        new[] { 2, 2, 9, 1, 1 },
    };

    // ISO/IEC 24724 Table 14: finder sequences by number of finders (2 to 11), as 2 x finder + variant (1: reversed).
    private static readonly int[][] Sequences =
    {
        new[] { 0, 1 },
        new[] { 0, 3, 2 },
        new[] { 0, 5, 2, 7 },
        new[] { 0, 9, 2, 7, 4 },
        new[] { 0, 9, 2, 7, 6, 11 },
        new[] { 0, 9, 2, 7, 8, 11, 10 },
        new[] { 0, 1, 2, 3, 4, 5, 6, 7 },
        new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 },
        new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 },
        new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 },
    };

    private static readonly string[] DateAis = { "11", "13", "15", "17" };

    private const string AlphanumericSpecials = "*,-./";
    private const string Iso646Specials = "!\"%&'()*+,-./:;<=>?_ ";

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        for (var g = from | 1; g + 21 < count; g += 2)
        {
            var match = TryAt(runs, count, g);
            if (match is not null) return match;
        }

        return null;
    }

    /// <summary>Guard bar at run <paramref name="g"/>, the check character at runs g + 1 to g + 8, finder A at g + 9 to g + 13.</summary>
    private static LinearMatch? TryAt(int[] runs, int count, int g)
    {
        if (!Matches(runs, g + 9, Finders[0], reversed: false)) return null;
        var unit = Runs.Sum(runs, g + 9, 5) / 15.0;
        if (runs[g] < unit * 0.4 || runs[g] > unit * 1.8 || runs[g - 1] < unit * 0.7) return null;

        var check = Value(Elements(runs, g + 1, 8, false), 17, Groups, oddFromQuotient: true, oddNoNarrow: false);
        if (check < 0) return null;
        var symbolCharacters = check / 211 + 4;
        if (symbolCharacters < 4 || symbolCharacters > 22) return null;
        var finders = (symbolCharacters + 1) / 2;
        var sequence = Sequences[finders - 2];

        // Pair p: character 2p, its finder, character 2p + 1 reversed; 21 runs a pair. The data ends before run end.
        var end = g + 1 + 21 * (finders - 1) + 13 + (symbolCharacters % 2 == 0 ? 8 : 0);
        if (end + (end % 2 == 0 ? 3 : 2) > count) return null;
        var values = new int[symbolCharacters];
        var widths = new int[symbolCharacters][];
        values[0] = check;
        for (var pair = 0; pair < finders; pair++)
        {
            var at = g + 1 + 21 * pair;
            var finder = sequence[pair];
            if (!Matches(runs, at + 8, Finders[finder / 2], reversed: finder % 2 == 1)) return null;
            if (pair > 0)
            {
                values[2 * pair] = Value(Elements(runs, at, 8, false), 17, Groups, true, false);
                if (values[2 * pair] < 0) return null;
            }

            if (2 * pair + 1 < symbolCharacters)
            {
                values[2 * pair + 1] = Value(Elements(runs, at + 13, 8, true), 17, Groups, true, false);
                if (values[2 * pair + 1] < 0) return null;
            }
        }

        // The guard: a bar and a space of one module each, after a one-module space when the last character ends with a bar.
        if (end % 2 == 0)
        {
            if (runs[end] > unit * 1.8) return null;
            end++;
        }

        if (runs[end] < unit * 0.4 || runs[end] > unit * 1.8 || runs[end + 1] < unit * 0.7) return null;

        // Weights 3^k mod 211, in a row chosen by the finder each data character sits beside.
        var checksum = 0;
        for (var i = 1; i < symbolCharacters; i++)
        {
            widths[i] = CharacterWidths(values[i]);
            var row = 2 * sequence[i / 2] + i % 2 - 1;
            var weight = PowMod(3, 8 * row, 211);
            foreach (var width in widths[i])
            {
                checksum += width * weight;
                weight = weight * 3 % 211;
            }
        }
        if (211 * (symbolCharacters - 4) + checksum % 211 != check) return null;

        var bits = new bool[12 * (symbolCharacters - 1)];
        for (var i = 1; i < symbolCharacters; i++)
        {
            for (var b = 0; b < 12; b++) bits[12 * (i - 1) + b] = ((values[i] >> (11 - b)) & 1) != 0;
        }

        var text = Parse(bits, symbolCharacters);
        return text is null ? null : new LinearMatch(BarcodeType.Gs1DataBarExpanded, text, "]e0", g, end + 1, isGs1: true);
    }

    private static int[] CharacterWidths(int value)
    {
        foreach (var g in Groups)
        {
            if (value > g.Last) continue;
            var v = value - g.First;
            var odd = Widths(v / g.EvenCount, g.OddModules, 4, g.OddWidest, false);
            var even = Widths(v % g.EvenCount, g.EvenModules, 4, g.EvenWidest, true);
            return new[] { odd[0], even[0], odd[1], even[1], odd[2], even[2], odd[3], even[3] };
        }

        throw new InvalidOperationException("Character value out of range.");
    }

    private static int PowMod(int b, int e, int m)
    {
        var result = 1;
        for (var i = 0; i < e; i++) result = result * b % m;
        return result;
    }

    /// <summary>The GS1 element string (FNC1 as the group separator) the data bits hold, or <c>null</c>.</summary>
    internal static string? Parse(bool[] bits, int symbolCharacters)
    {
        var reader = new Bits(bits);
        var text = new StringBuilder();
        try
        {
            reader.Read(1); // linkage flag: a 2D composite component follows
            int start;
            if (reader.Read(1) == 1)
            {
                // Method 1: (01) with its indicator digit, then general-purpose data.
                if (!Vls(reader, symbolCharacters)) return null;
                text.Append("01");
                Gtin(reader, text, reader.Read(4));
                start = reader.Position;
            }
            else if (reader.Peek(1) == 0)
            {
                reader.Read(1);
                if (!Vls(reader, symbolCharacters)) return null; // method 2: general-purpose data only
                start = reader.Position;
            }
            else
            {
                var method = reader.Read(3); // 1xx after "0"
                if (method == 0b100)
                {
                    // 0100: (01) and (3103), weight in kilograms to three decimals.
                    text.Append("01");
                    Gtin(reader, text, 9);
                    text.Append("3103").Append(Pad(reader.Read(15), 6));
                    return text.ToString();
                }

                if (method == 0b101)
                {
                    // 0101: (01) and (3202) or (3203), weight in pounds.
                    text.Append("01");
                    Gtin(reader, text, 9);
                    var weight = reader.Read(15);
                    text.Append(weight < 10000 ? "3202" : "3203").Append(Pad(weight < 10000 ? weight : weight - 10000, 6));
                    return text.ToString();
                }

                var more = reader.Read(1);
                if (method == 0b110)
                {
                    // 01100: (01) and (392x), price; 01101: (01) and (393x), price with ISO currency.
                    if (!Vls(reader, symbolCharacters)) return null;
                    text.Append("01");
                    Gtin(reader, text, 9);
                    var decimals = reader.Read(2);
                    text.Append(more == 0 ? "392" : "393").Append((char)('0' + decimals));
                    if (more == 1) text.Append(Pad(reader.Read(10), 3));
                    start = reader.Position;
                }
                else
                {
                    // 0111xyz: (01), (310x) or (320x) weight, and a date AI.
                    var variant = more << 2 | reader.Read(2);
                    text.Append("01");
                    Gtin(reader, text, 9);
                    var weight = reader.Read(20);
                    text.Append(variant % 2 == 0 ? "310" : "320").Append((char)('0' + weight / 100000)).Append(Pad(weight % 100000, 6));
                    var date = reader.Read(16);
                    if (date != 38400)
                    {
                        var day = date % 32;
                        date /= 32;
                        var month = date % 12 + 1;
                        var year = date / 12;
                        text.Append(DateAis[variant / 2]).Append(Pad(year, 2)).Append(Pad(month, 2)).Append(Pad(day, 2));
                    }

                    return text.ToString();
                }
            }

            reader.Position = start;
            if (!GeneralPurpose(reader, text)) return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        while (text.Length > 0 && text[text.Length - 1] == Fnc1) text.Length--;
        return text.Length == 0 ? null : text.ToString();
    }

    /// <summary>The variable length symbol field: the symbol character count's parity and whether it is over 14.</summary>
    private static bool Vls(Bits reader, int symbolCharacters)
    {
        var odd = reader.Read(1) == 1;
        var over14 = reader.Read(1) == 1;
        return odd == (symbolCharacters % 2 == 1) && over14 == (symbolCharacters > 14);
    }

    /// <summary>A GTIN-14: the indicator digit, 12 digits in four 10-bit groups, and its check digit.</summary>
    private static void Gtin(Bits reader, StringBuilder text, int indicator)
    {
        var digits = new StringBuilder(13).Append((char)('0' + indicator));
        for (var i = 0; i < 4; i++)
        {
            var group = reader.Read(10);
            if (group > 999) throw new InvalidOperationException("Not three digits.");
            digits.Append(Pad(group, 3));
        }

        var gtin = digits.ToString();
        text.Append(gtin).Append(DataBarDecoder.CheckDigit(gtin));
    }

    private static string Pad(int value, int digits) => value.ToString("D" + digits, CultureInfo.InvariantCulture);

    private enum Mode { Numeric, Alphanumeric, Iso646 }

    /// <summary>General-purpose data: numeric pairs, alphanumeric and ISO 646 characters, with latches between them.</summary>
    private static bool GeneralPurpose(Bits reader, StringBuilder text)
    {
        var mode = Mode.Numeric;
        while (true)
        {
            var left = reader.Available;
            if (mode == Mode.Numeric)
            {
                if (left < 4) return true;
                if (reader.Peek(4) == 0)
                {
                    reader.Read(4);
                    mode = Mode.Alphanumeric;
                    continue;
                }

                if (left < 7)
                {
                    // A final single digit in four bits.
                    var v = reader.Read(4);
                    if (v > 10) return false;
                    text.Append((char)('0' + v - 1));
                    return true;
                }

                var pair = reader.Read(7) - 8;
                if (pair < 0) return false;
                AppendNumeric(text, pair / 11);
                AppendNumeric(text, pair % 11);
                continue;
            }

            if (left < 5)
            {
                return true; // padding
            }

            if (reader.Peek(3) == 0)
            {
                reader.Read(3);
                mode = Mode.Numeric;
                continue;
            }

            var five = reader.Peek(5);
            if (five == 0b00100)
            {
                reader.Read(5);
                mode = mode == Mode.Alphanumeric ? Mode.Iso646 : Mode.Alphanumeric;
                continue;
            }

            if (five >= 5 && five <= 15)
            {
                reader.Read(5);
                if (five == 15)
                {
                    text.Append(Fnc1);
                    mode = Mode.Numeric;
                }
                else
                {
                    text.Append((char)('0' + five - 5));
                }

                continue;
            }

            if (mode == Mode.Alphanumeric)
            {
                if (left < 6) return true;
                var six = reader.Read(6);
                if (six >= 32 && six <= 57) text.Append((char)('A' + six - 32));
                else if (six >= 58 && six <= 62) text.Append(AlphanumericSpecials[six - 58]);
                else return false;
                continue;
            }

            if (left < 7) return true;
            var seven = reader.Peek(7);
            if (seven >= 64 && seven <= 89)
            {
                reader.Read(7);
                text.Append((char)('A' + seven - 64));
                continue;
            }

            if (seven >= 90 && seven <= 115)
            {
                reader.Read(7);
                text.Append((char)('a' + seven - 90));
                continue;
            }

            if (left < 8) return true;
            var eight = reader.Read(8);
            if (eight < 232 || eight > 252) return false;
            text.Append(Iso646Specials[eight - 232]);
        }
    }

    private static void AppendNumeric(StringBuilder text, int digit) => text.Append(digit == 10 ? Fnc1 : (char)('0' + digit));

    private sealed class Bits
    {
        private readonly bool[] _bits;

        public Bits(bool[] bits) => _bits = bits;

        public int Position { get; set; }

        public int Available => _bits.Length - Position;

        public int Read(int count)
        {
            var value = Peek(count);
            Position += count;
            return value;
        }

        public int Peek(int count)
        {
            if (count > Available) throw new InvalidOperationException("Read past the end of the data.");
            var value = 0;
            for (var i = 0; i < count; i++) value = value << 1 | (_bits[Position + i] ? 1 : 0);
            return value;
        }
    }
}
