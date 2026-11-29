namespace TerraFluent.Barcode.Reader.Common;

/// <summary>Arithmetic in GF(2^m), by logarithm and exponent tables.</summary>
internal sealed class GaloisField
{
    private readonly int[] _exp;
    private readonly int[] _log;

    public GaloisField(int primitive, int size, int generatorBase)
    {
        Size = size;
        GeneratorBase = generatorBase;
        _exp = new int[size * 2];
        _log = new int[size];
        var x = 1;
        for (var i = 0; i < size - 1; i++)
        {
            _exp[i] = x;
            _log[x] = i;
            x <<= 1;
            if (x >= size) x ^= primitive;
        }

        for (var i = size - 1; i < _exp.Length; i++) _exp[i] = _exp[i - (size - 1)];
    }

    /// <summary>QR Code: x^8 + x^4 + x^3 + x^2 + 1, generator roots a^0..a^(n-1).</summary>
    public static readonly GaloisField QrCode = new(0x11D, 256, 0);

    /// <summary>Data Matrix: x^8 + x^5 + x^3 + x^2 + 1, generator roots a^1..a^n.</summary>
    public static readonly GaloisField DataMatrix = new(0x12D, 256, 1);

    /// <summary>Aztec Code: 4-bit words for the mode message, 6- to 12-bit data words, roots a^1..a^n.</summary>
    public static readonly GaloisField Aztec4 = new(0x13, 16, 1);
    public static readonly GaloisField Aztec6 = new(0x43, 64, 1);
    public static readonly GaloisField Aztec10 = new(0x409, 1024, 1);
    public static readonly GaloisField Aztec12 = new(0x1069, 4096, 1);

    public int Size { get; }

    /// <summary>The exponent of the first root of the generator polynomial.</summary>
    public int GeneratorBase { get; }

    /// <summary>a^power, for any non-negative power.</summary>
    public int Exp(int power) => _exp[power % (Size - 1)];

    public int Log(int value)
    {
        if (value == 0) throw new ArgumentException("Zero has no logarithm.", nameof(value));
        return _log[value];
    }

    public int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : _exp[_log[a] + _log[b]];

    public int Inverse(int a)
    {
        if (a == 0) throw new DivideByZeroException();
        return _exp[Size - 1 - _log[a]];
    }

    public int Divide(int a, int b) => a == 0 ? 0 : Multiply(a, Inverse(b));
}
