namespace TerraFluent.Barcode.Reader.Imaging;

/// <summary>A thresholded image: one byte per pixel, 1 = dark.</summary>
internal sealed class BitImage
{
    public BitImage(int width, int height, byte[] bits)
    {
        Width = width;
        Height = height;
        Bits = bits;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Bits { get; }

    /// <summary>
    /// The luminance the bits were thresholded from, when one global threshold was used:
    /// angled scan lines interpolate it for sub-pixel edges. A pixel is dark when its
    /// luminance is at most <see cref="Threshold"/> (above it, if <see cref="GreyInverted"/>).
    /// </summary>
    public byte[]? Grey { get; init; }

    public int Threshold { get; init; }

    public bool GreyInverted { get; init; }

    public bool this[int x, int y] => Bits[y * Width + x] != 0;

    /// <summary>Dark-or-light at a point, or <c>null</c> outside the image.</summary>
    public bool? Sample(double x, double y)
    {
        var ix = (int)Math.Floor(x);
        var iy = (int)Math.Floor(y);
        if (ix < 0 || iy < 0 || ix >= Width || iy >= Height) return null;
        return Bits[iy * Width + ix] != 0;
    }

    public BitImage Inverted()
    {
        var bits = new byte[Bits.Length];
        for (var i = 0; i < bits.Length; i++) bits[i] = (byte)(Bits[i] ^ 1);
        return new BitImage(Width, Height, bits) { Grey = Grey, Threshold = Threshold, GreyInverted = !GreyInverted };
    }
}
