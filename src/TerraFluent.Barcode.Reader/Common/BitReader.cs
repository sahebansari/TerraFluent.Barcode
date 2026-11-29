namespace TerraFluent.Barcode.Reader.Common;

/// <summary>Reads big-endian bit fields from a byte array.</summary>
internal sealed class BitReader
{
    private readonly byte[] _bytes;
    private readonly int _length;
    private int _position;

    public BitReader(byte[] bytes)
        : this(bytes, bytes.Length * 8)
    {
    }

    /// <summary>Reads only the first <paramref name="bitCount"/> bits of <paramref name="bytes"/>.</summary>
    public BitReader(byte[] bytes, int bitCount)
    {
        _bytes = bytes;
        _length = Math.Min(bitCount, bytes.Length * 8);
    }

    public int Available => _length - _position;

    /// <summary>The next <paramref name="bits"/> bits, without moving past them.</summary>
    public int Peek(int bits)
    {
        var position = _position;
        var value = Read(bits);
        _position = position;
        return value;
    }

    public int Read(int bits)
    {
        if (bits > Available) throw new InvalidOperationException("Read past the end of the bit stream.");
        var value = 0;
        for (var i = 0; i < bits; i++, _position++)
        {
            value = (value << 1) | ((_bytes[_position >> 3] >> (7 - (_position & 7))) & 1);
        }

        return value;
    }
}
