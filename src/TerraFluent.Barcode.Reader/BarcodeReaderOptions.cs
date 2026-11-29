namespace TerraFluent.Barcode.Reader;

/// <summary>Settings for <see cref="BarcodeReader"/>. The defaults suit clean images of any supported format.</summary>
public sealed class BarcodeReaderOptions
{
    /// <summary>Largest image accepted, in pixels (64 megapixels).</summary>
    public const long DefaultMaxImagePixels = 64L * 1024 * 1024;

    /// <summary>
    /// The formats to look for, or <c>null</c> (the default) for every format the reader supports.
    /// Fewer formats make reading faster and rule out misreads as another format.
    /// <see cref="BarcodeType.Code128"/> also finds <see cref="BarcodeType.Gs1Code128"/>,
    /// <see cref="BarcodeType.Itf"/> also finds <see cref="BarcodeType.Itf14"/>, and
    /// <see cref="BarcodeType.Ean13"/> also finds <see cref="BarcodeType.UpcA"/>.
    /// </summary>
    public IReadOnlyCollection<BarcodeType>? Formats { get; set; }

    /// <summary>
    /// Spends more time on hard images: scans every row for linear barcodes, adds a
    /// thresholding pass that copes with uneven lighting, and also tries light-on-dark codes.
    /// </summary>
    public bool TryHarder { get; set; }

    /// <summary>Also looks for light-on-dark (inverted) codes. Implied by <see cref="TryHarder"/>.</summary>
    public bool TryInverted { get; set; }

    /// <summary>
    /// Reads Code 39 as Full ASCII (for example <c>+A</c> as <c>a</c>). Off by default, because
    /// plain Code 39 text such as <c>A+B</c> would otherwise change.
    /// </summary>
    public bool Code39FullAscii { get; set; }

    /// <summary>Requires a Code 39 modulo 43 check character, verifies it and removes it from the text.</summary>
    public bool Code39Checksum { get; set; }

    /// <summary>Keeps the Codabar start and stop characters (A, B, C or D) in the text.</summary>
    public bool CodabarStartStop { get; set; }

    /// <summary>Largest image accepted, in pixels; larger images throw <see cref="ArgumentException"/>.</summary>
    public long MaxImagePixels { get; set; } = DefaultMaxImagePixels;

    internal bool Allows(BarcodeType type) => Formats is null || Formats.Contains(type);
}
