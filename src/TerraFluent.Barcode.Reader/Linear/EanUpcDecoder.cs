namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>EAN-13, UPC-A and EAN-8 (ISO/IEC 15420), with EAN-2 and EAN-5 add-ons after EAN-13 and UPC-A.</summary>
internal sealed class EanUpcDecoder : ILinearDecoder
{
    // Module widths of the L (odd parity) digit patterns, space first. R patterns have the
    // same widths starting with a bar; G patterns are the L widths reversed.
    private static readonly int[][] LWidths =
    {
        new[] { 3, 2, 1, 1 }, new[] { 2, 2, 2, 1 }, new[] { 2, 1, 2, 2 }, new[] { 1, 4, 1, 1 }, new[] { 1, 1, 3, 2 },
        new[] { 1, 2, 3, 1 }, new[] { 1, 1, 1, 4 }, new[] { 1, 3, 1, 2 }, new[] { 1, 2, 1, 3 }, new[] { 3, 1, 1, 2 },
    };

    private static readonly int[][] GWidths = LWidths.Select(w => Enumerable.Reverse(w).ToArray()).ToArray();

    // Parity of the six left-hand digits (bit set = G), by the implied first digit of an EAN-13.
    private static readonly int[] FirstDigitParity = { 0x00, 0x0B, 0x0D, 0x0E, 0x13, 0x19, 0x1C, 0x15, 0x16, 0x1A };

    // Add-on parity (bit set = G, first digit in the highest bit): EAN-5 by its check value, EAN-2 by the value modulo 4.
    private static readonly int[] Ean5Parity = { 0x18, 0x14, 0x12, 0x11, 0x0C, 0x06, 0x03, 0x0A, 0x09, 0x05 };
    private static readonly int[] Ean2Parity = { 0x0, 0x1, 0x2, 0x3 };
    private static readonly int[] AddOnGuard = { 1, 1, 2 };
    private static readonly int[] AddOnSeparator = { 1, 1 };

    private static readonly int[] Guard = { 1, 1, 1 };
    private static readonly int[] Centre = { 1, 1, 1, 1, 1 };
    private const double MaxVariance = 0.3;

    public LinearMatch? Decode(int[] runs, int count, int from, BarcodeReaderOptions options)
    {
        var wantEan13 = options.Allows(BarcodeType.Ean13) || options.Allows(BarcodeType.UpcA);
        var wantEan8 = options.Allows(BarcodeType.Ean8);
        for (var i = from | 1; i + 3 < count; i += 2)
        {
            if (Runs.Variance(runs, i, Guard, 3) > MaxVariance) continue;
            var unit = Runs.Sum(runs, i, 3) / 3.0;
            if (runs[i - 1] < unit * 5) continue; // quiet zone (7 to 11 modules nominal)

            if (wantEan13)
            {
                var digits = ReadDigits(runs, count, i, 6, unit, out var parity, out var end);
                if (digits is not null)
                {
                    var first = Array.IndexOf(FirstDigitParity, parity);
                    if (first >= 0)
                    {
                        var code = (char)('0' + first) + digits;
                        if (CheckDigitValid(code))
                        {
                            var addOn = ReadAddOn(runs, count, end, unit, out var addOnEnd);
                            var id = addOn is null ? "]E0" : "]E3";
                            if (addOn is not null) end = addOnEnd;
                            if (first == 0 && options.Allows(BarcodeType.UpcA))
                            {
                                return new LinearMatch(BarcodeType.UpcA, code.Substring(1), id, i, end) { AddOn = addOn };
                            }

                            if (options.Allows(BarcodeType.Ean13)) return new LinearMatch(BarcodeType.Ean13, code, id, i, end) { AddOn = addOn };
                        }
                    }
                }
            }

            if (wantEan8)
            {
                var digits = ReadDigits(runs, count, i, 4, unit, out var parity, out var end);
                if (digits is not null && parity == 0 && CheckDigitValid(digits))
                {
                    return new LinearMatch(BarcodeType.Ean8, digits, "]E4", i, end);
                }
            }
        }

        return null;
    }

    /// <summary>Reads guard, <paramref name="half"/> digits, centre guard, <paramref name="half"/> digits, guard.</summary>
    private static string? ReadDigits(int[] runs, int count, int guardAt, int half, double unit, out int parity, out int end)
    {
        parity = 0;
        end = 0;
        var length = 3 + half * 4 + 5 + half * 4 + 3;
        if (guardAt + length >= count) return null;

        var chars = new char[half * 2];
        var pos = guardAt + 3;
        for (var d = 0; d < half; d++, pos += 4)
        {
            var digit = BestDigit(runs, pos, true, out var isG);
            if (digit < 0) return null;
            chars[d] = (char)('0' + digit);
            parity = (parity << 1) | (isG ? 1 : 0);
        }

        if (Runs.Variance(runs, pos, Centre, 5) > MaxVariance) return null;
        pos += 5;
        for (var d = 0; d < half; d++, pos += 4)
        {
            var digit = BestDigit(runs, pos, false, out _);
            if (digit < 0) return null;
            chars[half + d] = (char)('0' + digit);
        }

        if (Runs.Variance(runs, pos, Guard, 3) > MaxVariance) return null;
        pos += 3;
        if (runs[pos] < unit * 5) return null; // trailing quiet zone
        end = pos;
        return new string(chars);
    }

    /// <summary>
    /// Reads an EAN-5 or EAN-2 add-on 7 to 12 modules after the main symbol (whose trailing
    /// light run is <paramref name="gap"/>): guard 1-1-2, then digits separated by 1-1.
    /// </summary>
    private static string? ReadAddOn(int[] runs, int count, int gap, double unit, out int end)
    {
        end = gap;
        if (runs[gap] < unit * 5 || runs[gap] > unit * 16) return null;
        var pos = gap + 1;
        if (pos + 3 >= count || Runs.Variance(runs, pos, AddOnGuard, 4) > MaxVariance) return null;
        pos += 3;
        var digits = new System.Text.StringBuilder(5);
        var parity = 0;
        while (digits.Length < 5 && pos + 4 < count)
        {
            var digit = BestDigit(runs, pos, true, out var isG);
            if (digit < 0) break;
            digits.Append((char)('0' + digit));
            parity = (parity << 1) | (isG ? 1 : 0);
            pos += 4;
            if (digits.Length == 5 || pos + 2 >= count || runs[pos] > unit * 3) break; // quiet zone: the add-on has ended
            if (Runs.Variance(runs, pos, AddOnSeparator, 2) > MaxVariance) break;
            pos += 2;
        }

        if (pos >= count || runs[pos] < unit * 3) return null; // the add-on needs a quiet zone after it
        var text = digits.ToString();
        if (text.Length == 2 && Ean2Parity[int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) % 4] == parity)
        {
            end = pos;
            return text;
        }

        if (text.Length == 5)
        {
            var check = (3 * (text[0] + text[2] + text[4] - 3 * '0') + 9 * (text[1] + text[3] - 2 * '0')) % 10;
            if (Ean5Parity[check] != parity) return null;
            end = pos;
            return text;
        }

        return null;
    }

    private static int BestDigit(int[] runs, int offset, bool allowG, out bool isG)
    {
        isG = false;
        var best = -1;
        var bestVariance = MaxVariance;
        for (var d = 0; d < 10; d++)
        {
            var v = Runs.Variance(runs, offset, LWidths[d], 7);
            if (v < bestVariance)
            {
                bestVariance = v;
                best = d;
                isG = false;
            }

            if (!allowG) continue;
            v = Runs.Variance(runs, offset, GWidths[d], 7);
            if (v < bestVariance)
            {
                bestVariance = v;
                best = d;
                isG = true;
            }
        }

        return best;
    }

    internal static bool CheckDigitValid(string digits)
    {
        var sum = 0;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            var weight = (digits.Length - 2 - i) % 2 == 0 ? 3 : 1;
            sum += (digits[i] - '0') * weight;
        }

        return (10 - sum % 10) % 10 == digits[digits.Length - 1] - '0';
    }
}
