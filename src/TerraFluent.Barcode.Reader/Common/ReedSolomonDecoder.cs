namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// Corrects errors in a Reed-Solomon codeword block: syndromes, then the error-locator
/// polynomial by the Berlekamp-Massey algorithm, its roots by Chien search, and the
/// error values by Forney's formula.
/// </summary>
internal static class ReedSolomonDecoder
{
    /// <summary>
    /// Corrects <paramref name="block"/> in place. The first element is the coefficient of
    /// the highest power; the last <paramref name="checkWords"/> elements are check words.
    /// Returns the number of words corrected, or -1 if the block has too many errors.
    /// </summary>
    public static int Decode(GaloisField field, int[] block, int checkWords)
    {
        var n = block.Length;
        var syndromes = new int[checkWords];
        var anyError = false;
        for (var j = 0; j < checkWords; j++)
        {
            var root = field.Exp(field.GeneratorBase + j);
            var value = 0;
            foreach (var word in block) value = field.Multiply(value, root) ^ word;
            syndromes[j] = value;
            anyError |= value != 0;
        }

        if (!anyError) return 0;

        // Berlekamp-Massey: the shortest LFSR (error locator, lowest power first) generating the syndromes.
        var locator = new int[checkWords + 1];
        var previous = new int[checkWords + 1];
        locator[0] = previous[0] = 1;
        int length = 0, shift = 1, previousDiscrepancy = 1;
        for (var k = 0; k < checkWords; k++)
        {
            var discrepancy = syndromes[k];
            for (var i = 1; i <= length; i++) discrepancy ^= field.Multiply(locator[i], syndromes[k - i]);
            if (discrepancy == 0)
            {
                shift++;
                continue;
            }

            var scale = field.Divide(discrepancy, previousDiscrepancy);
            if (2 * length <= k)
            {
                var copy = (int[])locator.Clone();
                for (var i = 0; i + shift <= checkWords; i++) locator[i + shift] ^= field.Multiply(scale, previous[i]);
                length = k + 1 - length;
                previous = copy;
                previousDiscrepancy = discrepancy;
                shift = 1;
            }
            else
            {
                for (var i = 0; i + shift <= checkWords; i++) locator[i + shift] ^= field.Multiply(scale, previous[i]);
                shift++;
            }
        }

        if (length == 0 || 2 * length > checkWords) return -1;

        // Error evaluator: syndromes(x) * locator(x) mod x^checkWords.
        var evaluator = new int[checkWords];
        for (var i = 0; i < checkWords; i++)
        {
            var value = 0;
            for (var j = 0; j <= Math.Min(i, length); j++) value ^= field.Multiply(locator[j], syndromes[i - j]);
            evaluator[i] = value;
        }

        // Chien search over every position; position p holds the coefficient of x^(n-1-p).
        var found = 0;
        for (var p = 0; p < n; p++)
        {
            var power = n - 1 - p;
            var xInverse = field.Exp((field.Size - 1 - power % (field.Size - 1)) % (field.Size - 1));
            if (Evaluate(field, locator, length, xInverse) != 0) continue;

            // Forney: e = X^(1-b) * evaluator(X^-1) / locator'(X^-1).
            var derivative = 0;
            for (var i = 1; i <= length; i += 2) derivative ^= field.Multiply(locator[i], Power(field, xInverse, i - 1));
            if (derivative == 0) return -1;
            var magnitude = field.Divide(Evaluate(field, evaluator, checkWords - 1, xInverse), derivative);
            var xPower = ((1 - field.GeneratorBase) % (field.Size - 1) + (field.Size - 1)) % (field.Size - 1);
            magnitude = field.Multiply(magnitude, Power(field, field.Exp(power % (field.Size - 1)), xPower));
            block[p] ^= magnitude;
            found++;
        }

        return found == length ? found : -1;
    }

    private static int Evaluate(GaloisField field, int[] poly, int degree, int x)
    {
        var value = 0;
        for (var i = degree; i >= 0; i--) value = field.Multiply(value, x) ^ poly[i];
        return value;
    }

    private static int Power(GaloisField field, int x, int exponent)
    {
        if (exponent == 0) return 1;
        if (x == 0) return 0;
        return field.Exp(field.Log(x) * exponent % (field.Size - 1));
    }
}
