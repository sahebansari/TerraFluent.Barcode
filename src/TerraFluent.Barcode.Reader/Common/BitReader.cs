namespace TerraFluent.Barcode.Reader.Common;

/// <summary>Reads big-endian bit fields from a byte array.</summary>
internal sealed class BitReader
{
    private readonly byte[] _bytes;
    private int _position;

    public BitReader(byte[] bytes) => _bytes = bytes;

    public int Available => _bytes.Length * 8 - _position;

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
