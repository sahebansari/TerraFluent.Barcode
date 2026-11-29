namespace TerraFluent.Barcode.Reader;

/// <summary>A barcode or QR code found in an image.</summary>
public sealed class BarcodeResult
{
    internal BarcodeResult(BarcodeType type, string text, byte[] bytes, string symbologyIdentifier, IReadOnlyList<BarcodePoint> corners)
    {
        Type = type;
        Text = text;
        Bytes = bytes;
        SymbologyIdentifier = symbologyIdentifier;
        Corners = corners;
    }

    /// <summary>The format of the code.</summary>
    public BarcodeType Type { get; }

    /// <summary>
    /// The decoded text. In GS1 codes (see <see cref="IsGs1"/>), the FNC1 separators between
    /// variable-length element strings are the group separator character U+001D.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The payload as bytes, before any character-set decoding. For QR codes with binary
    /// content, use these rather than <see cref="Text"/>.
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// The AIM symbology identifier (ISO/IEC 15424) a scanner would send before the data,
    /// such as <c>]Q1</c> for a QR code or <c>]C1</c> for GS1-128.
    /// </summary>
    public string SymbologyIdentifier { get; }

    /// <summary>Whether the data is a GS1 element string (GS1-128, or a QR code with FNC1 in first position).</summary>
    public bool IsGs1 { get; init; }

    /// <summary>
    /// The corners of the code in the image, clockwise from the top-left corner of the symbol
    /// as printed (so a code upside down in the image starts at its bottom-right pixel corner).
    /// Linear barcodes give the corners of the scanned part of the bars.
    /// </summary>
    public IReadOnlyList<BarcodePoint> Corners { get; }

    /// <summary>The QR code version (1-40), or <c>null</c> for other formats.</summary>
    public int? QrVersion { get; init; }

    /// <summary>The QR code error-correction level, or <c>null</c> for other formats.</summary>
    public QrErrorCorrectionLevel? QrErrorCorrection { get; init; }

    /// <summary>How many codewords error correction repaired (0 for a clean read and for linear barcodes).</summary>
    public int ErrorsCorrected { get; init; }

    /// <summary>The format and text, for debugging.</summary>
    public override string ToString() => $"{Type}: {Text}";
}
