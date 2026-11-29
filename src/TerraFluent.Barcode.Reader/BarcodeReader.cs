using TerraFluent.Barcode.Reader.Aztec;
using TerraFluent.Barcode.Reader.DataMatrix;
using TerraFluent.Barcode.Reader.Imaging;
using TerraFluent.Barcode.Reader.Linear;
using TerraFluent.Barcode.Reader.MaxiCode;
using TerraFluent.Barcode.Reader.Pdf417;
using TerraFluent.Barcode.Reader.Postal;
using TerraFluent.Barcode.Reader.QrCode;

namespace TerraFluent.Barcode.Reader;

/// <summary>
/// Reads barcodes and QR codes from images. Start here:
/// <c>BarcodeReader.Read(File.ReadAllBytes("label.png"))?.Text</c>.
/// </summary>
/// <remarks>
/// Supported formats: <see cref="BarcodeType.QrCode"/>, <see cref="BarcodeType.DataMatrix"/>, <see cref="BarcodeType.Pdf417"/>,
/// <see cref="BarcodeType.Aztec"/>, <see cref="BarcodeType.Code128"/>, <see cref="BarcodeType.Gs1Code128"/>,
/// <see cref="BarcodeType.Code39"/>, <see cref="BarcodeType.Ean13"/>, <see cref="BarcodeType.Ean8"/>,
/// <see cref="BarcodeType.UpcA"/>, <see cref="BarcodeType.Itf"/>, <see cref="BarcodeType.Itf14"/> and
/// <see cref="BarcodeType.Codabar"/>. All are found at any rotation; QR, Data Matrix and Aztec codes also mirrored.
/// All methods are thread-safe.
/// </remarks>
public static class BarcodeReader
{
    /// <summary>The formats this version of the reader can decode.</summary>
    public static IReadOnlyList<BarcodeType> SupportedFormats { get; } = new[]
    {
        BarcodeType.QrCode, BarcodeType.MicroQrCode, BarcodeType.RectangularMicroQrCode, BarcodeType.DataMatrix, BarcodeType.Pdf417, BarcodeType.Aztec, BarcodeType.MaxiCode, BarcodeType.Code128, BarcodeType.Gs1Code128,
        BarcodeType.Code39, BarcodeType.Ean13, BarcodeType.Ean8, BarcodeType.UpcA, BarcodeType.Itf, BarcodeType.Itf14, BarcodeType.Codabar,
        BarcodeType.Gs1DataBar, BarcodeType.Gs1DataBarLimited, BarcodeType.Gs1DataBarExpanded, BarcodeType.IntelligentMail,
    };

    /// <summary>Reads the first code found in an image file (PNG or JPEG), or returns <c>null</c> if there is none.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The data is not a valid PNG or JPEG image, or is too large.</exception>
    /// <exception cref="NotSupportedException">The data is another image format, such as GIF or WebP.</exception>
    public static BarcodeResult? Read(byte[] image, BarcodeReaderOptions? options = null) =>
        Read(BarcodeImage.Decode(image, (options ?? Default).MaxImagePixels), options);

    /// <summary>Reads the first code found in an image file read from a stream, or returns <c>null</c>.</summary>
    public static BarcodeResult? Read(Stream image, BarcodeReaderOptions? options = null) =>
        Read(BarcodeImage.Decode(image, (options ?? Default).MaxImagePixels), options);

    /// <summary>Reads the first code found in an image, or returns <c>null</c> if there is none.</summary>
    public static BarcodeResult? Read(BarcodeImage image, BarcodeReaderOptions? options = null) =>
        Scan(image, options ?? Default, all: false).FirstOrDefault();

    /// <summary>Reads the first code found in an image file on disk, or returns <c>null</c>.</summary>
    public static BarcodeResult? ReadFile(string path, BarcodeReaderOptions? options = null) =>
        Read(BarcodeImage.Load(path, (options ?? Default).MaxImagePixels), options);

    /// <summary>Reads every code found in an image file (PNG or JPEG). The list is empty if there are none.</summary>
    public static IReadOnlyList<BarcodeResult> ReadAll(byte[] image, BarcodeReaderOptions? options = null) =>
        ReadAll(BarcodeImage.Decode(image, (options ?? Default).MaxImagePixels), options);

    /// <summary>Reads every code found in an image file read from a stream.</summary>
    public static IReadOnlyList<BarcodeResult> ReadAll(Stream image, BarcodeReaderOptions? options = null) =>
        ReadAll(BarcodeImage.Decode(image, (options ?? Default).MaxImagePixels), options);

    /// <summary>Reads every code found in an image.</summary>
    public static IReadOnlyList<BarcodeResult> ReadAll(BarcodeImage image, BarcodeReaderOptions? options = null) =>
        Scan(image, options ?? Default, all: true);

    private static readonly BarcodeReaderOptions Default = new();

    private static List<BarcodeResult> Scan(BarcodeImage image, BarcodeReaderOptions options, bool all)
    {
        if (image is null) throw new ArgumentNullException(nameof(image));
        BarcodeImage.CheckSize(image.Width, image.Height, options.MaxImagePixels, nameof(image));

        var results = new List<BarcodeResult>();
        var seen = new HashSet<(BarcodeType, string)>();
        var global = Binarizer.Global(image);
        var passes = new List<Func<BitImage>> { () => global };
        if (options.TryHarder) passes.Add(() => Binarizer.Local(image));
        if (options.TryHarder || options.TryInverted) passes.Add(() => global.Inverted());

        foreach (var pass in passes)
        {
            var bits = pass();
            var found = new List<BarcodeResult>();
            var finders = new Lazy<List<FinderPatternFinder.Candidate>>(() => FinderPatternFinder.Find(bits, options.TryHarder));
            if (options.Allows(BarcodeType.QrCode)) found.AddRange(QrReader.Read(bits, finders.Value, all));
            if ((all || found.Count == 0) && (options.Allows(BarcodeType.MicroQrCode) || options.Allows(BarcodeType.RectangularMicroQrCode))) found.AddRange(CompactQrReader.Read(bits, finders.Value, options, all, found));
            if ((all || found.Count == 0) && options.Allows(BarcodeType.DataMatrix)) found.AddRange(DataMatrixReader.Read(bits, all));
            if ((all || found.Count == 0) && options.Allows(BarcodeType.Aztec)) found.AddRange(AztecReader.Read(bits, options.TryHarder, all));
            if ((all || found.Count == 0) && options.Allows(BarcodeType.MaxiCode)) found.AddRange(MaxiCodeReader.Read(bits, options.TryHarder, all));
            if ((all || found.Count == 0) && options.Allows(BarcodeType.Pdf417)) found.AddRange(Pdf417Reader.Read(bits, options.TryHarder, all));
            if (all || found.Count == 0) found.AddRange(LinearReader.Read(bits, options, options.TryHarder));
            if ((all || found.Count == 0) && options.Allows(BarcodeType.IntelligentMail)) found.AddRange(IntelligentMailReader.Read(bits, options.TryHarder, all));

            foreach (var result in found)
            {
                if (!seen.Add((result.Type, result.Text))) continue;
                results.Add(result);
                if (!all) return results;
            }
        }

        return results;
    }
}
