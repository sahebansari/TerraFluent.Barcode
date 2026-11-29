namespace TerraFluent.Barcode.Reader.Pdf417;

/// <summary>
/// Reed-Solomon error correction over the prime field GF(929), as PDF417 uses it: the
/// check words make the codeword polynomial divisible by (x - 3)(x - 3^2)...(x - 3^k).
/// Errors and erasures (codewords that could not be read) are corrected together:
/// Berlekamp-Massey started from the erasure locator, then Forney's formula.
/// </summary>
internal static class Pdf417ErrorCorrection
{
    private const int Mod = 929;
    private static readonly int[] Exp = new int[Mod];
    private static readonly int[] Log = new int[Mod];

    static Pdf417ErrorCorrection()
    {
        var v = 1;
        for (var i = 0; i < Mod - 1; i++)
        {
            Exp[i] = v;
            Log[v] = i;
            v = v * 3 % Mod;
        }

        Exp[Mod - 1] = 1;
    }

    private static int Mul(int a, int b) => a * b % Mod;

    private static int Add(int a, int b) => (a + b) % Mod;

    private static int Sub(int a, int b) => (a - b + Mod) % Mod;

    private static int Inverse(int a) => Exp[(Mod - 1 - Log[a]) % (Mod - 1)];

    /// <summary>3 raised to a power (any integer).</summary>
    private static int Power3(int e) => Exp[((e % (Mod - 1)) + (Mod - 1)) % (Mod - 1)];

    /// <summary>
    /// Corrects <paramref name="codewords"/> in place: the first element is the coefficient of the
    /// highest power and the last <paramref name="checkWords"/> elements are check words.
    /// <paramref name="erasures"/> are indices whose value is unknown. Returns the number of
    /// codewords changed, or -1 when there are too many errors.
    /// </summary>
    public static int Decode(int[] codewords, int checkWords, IReadOnlyCollection<int> erasures)
    {
        var n = codewords.Length;
        if (erasures.Count > checkWords) return -1;
        var syndromes = Syndromes(codewords, checkWords, out var anyError);
        if (!anyError) return 0;

        // Erasure locator: prod (1 - X x) over the erased positions, X = 3^(n - 1 - index).
        var lambda = new List<int> { 1 };
        foreach (var index in erasures) lambda = MultiplyLinear(lambda, Power3(n - 1 - index));

        // Berlekamp-Massey, starting from the erasure locator.
        var s = erasures.Count;
        var b = new List<int>(lambda);
        var length = s;
        var shift = 1;
        var lastDiscrepancy = 1;
        for (var r = s; r < checkWords; r++)
        {
            var d = syndromes[r];
            for (var i = 1; i <= length && i < lambda.Count; i++) d = Add(d, Mul(lambda[i], syndromes[r - i]));
            if (d == 0)
            {
                shift++;
                continue;
            }

            var factor = Mul(d, Inverse(lastDiscrepancy));
            var next = new List<int>(lambda);
            while (next.Count < b.Count + shift) next.Add(0);
            for (var i = 0; i < b.Count; i++) next[i + shift] = Sub(next[i + shift], Mul(factor, b[i]));
            if (2 * length <= r + s)
            {
                b = lambda;
                length = r + 1 + s - length;
                lastDiscrepancy = d;
                shift = 1;
            }
            else
            {
                shift++;
            }

            lambda = next;
        }

        while (lambda.Count > 1 && lambda[lambda.Count - 1] == 0) lambda.RemoveAt(lambda.Count - 1);
        var degree = lambda.Count - 1;
        if (degree == 0 || 2 * (degree - s) + s > checkWords) return -1;

        // Omega = S(x) * Lambda(x) mod x^checkWords.
        var omega = new int[checkWords];
        for (var i = 0; i < checkWords; i++)
        {
            var sum = 0;
            for (var j = 0; j <= i && j < lambda.Count; j++) sum = Add(sum, Mul(lambda[j], syndromes[i - j]));
            omega[i] = sum;
        }

        // Roots by trying every position (a Chien search over the codeword positions).
        var corrected = new int[n];
        Array.Copy(codewords, corrected, n);
        var found = 0;
        for (var index = 0; index < n; index++)
        {
            var x = Power3(n - 1 - index);
            var xInverse = Inverse(x);
            if (Evaluate(lambda, xInverse) != 0) continue;
            found++;

            // e = -Omega(X^-1) / Lambda'(X^-1)
            var derivative = 0;
            var power = 1;
            for (var i = 1; i < lambda.Count; i++)
            {
                derivative = Add(derivative, Mul(Mul(i % Mod, lambda[i]), power));
                power = Mul(power, xInverse);
            }

            if (derivative == 0) return -1;
            var value = Mul(Evaluate(omega, xInverse), Inverse(derivative));
            corrected[index] = Add(corrected[index], value); // received - e, with e = -value
        }

        if (found != degree) return -1;
        Syndromes(corrected, checkWords, out anyError);
        if (anyError) return -1;

        var changed = 0;
        for (var i = 0; i < n; i++)
        {
            if (corrected[i] != codewords[i]) changed++;
            codewords[i] = corrected[i];
        }

        return changed;
    }

    /// <summary>S_j = r(3^j) for j = 1..k, stored at index j - 1.</summary>
    private static int[] Syndromes(int[] codewords, int checkWords, out bool anyError)
    {
        var syndromes = new int[checkWords];
        anyError = false;
        for (var j = 0; j < checkWords; j++)
        {
            var root = Exp[j + 1];
            var value = 0;
            foreach (var c in codewords) value = Add(Mul(value, root), c);
            syndromes[j] = value;
            anyError |= value != 0;
        }

        return syndromes;
    }

    private static List<int> MultiplyLinear(List<int> poly, int x)
    {
        // poly * (1 - x * z), coefficients by ascending power.
        var result = new List<int>(poly) { 0 };
        for (var i = poly.Count; i > 0; i--) result[i] = Sub(result[i], Mul(x, poly[i - 1]));
        return result;
    }

    private static int Evaluate(IReadOnlyList<int> poly, int x)
    {
        var value = 0;
        for (var i = poly.Count - 1; i >= 0; i--) value = Add(Mul(value, x), poly[i]);
        return value;
    }
}
