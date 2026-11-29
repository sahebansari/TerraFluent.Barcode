using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TerraFluent.Barcode.Reader;

namespace TerraFluent.Barcode.Mcp;

/// <summary>The MCP tool that reads barcodes and QR codes from an image.</summary>
[McpServerToolType]
public sealed class ReaderTools
{
    /// <summary>Largest image accepted, as base64 characters (about 24 MB of file).</summary>
    public const int MaxImageBase64Length = 32 * 1024 * 1024;

    /// <summary>Largest image file accepted from a path, in bytes.</summary>
    public const long MaxImageFileBytes = 24L * 1024 * 1024;

    /// <summary>Largest image area decoded, in pixels: 64 megapixels.</summary>
    public const long MaxReadPixels = BarcodeReaderOptions.DefaultMaxImagePixels;

    /// <summary>Reads the codes in a PNG or JPEG image.</summary>
    [McpServerTool(Name = "read_barcode", Title = "Read barcode", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads barcodes and QR codes from a PNG or JPEG image: QR code, Micro QR, rMQR, Data Matrix, PDF417, Aztec, MaxiCode, Code 128, GS1-128, Code 39, EAN-13, EAN-8, UPC-A, ITF, ITF-14, Codabar, GS1 DataBar and USPS Intelligent Mail, at any rotation. " +
                 "Give the image as base64 (or a data: URI) in image, or the path of an image file on this computer in path. Returns each code's type, text, GS1 form, corner points and more.")]
    public static ReadBarcodeResult ReadBarcode(
        [Description("The image as base64, or a data:image/png;base64,... URI. Leave empty when giving path.")] string? image = null,
        [Description("Path of a PNG or JPEG file on the computer running this server. Leave empty when giving image.")] string? path = null,
        [Description("Read every code in the image instead of the first one found.")] bool all = false,
        [Description("Only look for these types, comma-separated (for example qr,code128,ean13). Default: every supported type.")] string? formats = null,
        [Description("Slower but more thorough: more scan lines and angles, a threshold that copes with shadows, and light-on-dark codes.")] bool tryHarder = false)
    {
        try
        {
            var bytes = LoadImage(image, path);
            var options = new BarcodeReaderOptions { TryHarder = tryHarder, MaxImagePixels = MaxReadPixels, Formats = ParseFormats(formats) };
            var found = all
                ? BarcodeReader.ReadAll(bytes, options)
                : BarcodeReader.Read(bytes, options) is { } first ? new[] { first } : Array.Empty<BarcodeResult>();
            var codes = found.Select(ReadCode.From).ToList();
            var message = codes.Count switch
            {
                0 => "No barcode or QR code was found." + (tryHarder ? string.Empty : " Try again with tryHarder for a difficult image."),
                1 => "Found 1 code.",
                _ => FormattableString.Invariant($"Found {codes.Count} codes."),
            };
            return new ReadBarcodeResult(codes, message);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    private static byte[] LoadImage(string? image, string? path)
    {
        if (string.IsNullOrEmpty(image) == string.IsNullOrEmpty(path)) throw new ArgumentException("Give either image (base64) or path, not both or neither.");
        if (!string.IsNullOrEmpty(path))
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new ArgumentException($"No file at '{path}'.");
            if (info.Length > MaxImageFileBytes)
            {
                throw new ArgumentException(FormattableString.Invariant($"The file is {info.Length:N0} bytes; this server reads images up to {MaxImageFileBytes:N0} bytes."));
            }

            return File.ReadAllBytes(info.FullName);
        }

        var base64 = image!;
        var comma = base64.IndexOf(',', StringComparison.Ordinal);
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) base64 = base64[(comma + 1)..];
        if (base64.Length > MaxImageBase64Length)
        {
            throw new ArgumentException(FormattableString.Invariant($"image is {base64.Length:N0} characters; this server accepts up to {MaxImageBase64Length:N0}."));
        }

        try
        {
            return Convert.FromBase64String(base64.Trim());
        }
        catch (FormatException)
        {
            throw new ArgumentException("image is not valid base64.");
        }
    }

    private static List<BarcodeType>? ParseFormats(string? formats)
    {
        if (string.IsNullOrWhiteSpace(formats)) return null;
        var result = new List<BarcodeType>();
        foreach (var part in formats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var type = BarcodeTools.ParseBarcodeType(part);
            if (!BarcodeReader.SupportedFormats.Contains(type))
            {
                throw new ArgumentException($"{FormatCatalog.DisplayName(type)} cannot be read yet.");
            }

            result.Add(type);
        }

        return result;
    }
}

/// <summary>What <c>read_barcode</c> found.</summary>
/// <param name="Codes">The codes, in the order they were found; empty if none.</param>
/// <param name="Message">A one-line summary.</param>
public sealed record ReadBarcodeResult(IReadOnlyList<ReadCode> Codes, string Message);

/// <summary>One code read from the image.</summary>
/// <param name="Type">The symbology id, as <c>generate_barcode</c> takes it (for example qr, code128, ean13).</param>
/// <param name="Name">The symbology's display name.</param>
/// <param name="Text">The decoded text.</param>
/// <param name="Gs1Text">GS1 data with application identifiers in brackets, or null.</param>
/// <param name="AddOn">An EAN-2 or EAN-5 add-on, or null.</param>
/// <param name="SymbologyIdentifier">The AIM symbology identifier, such as ]Q1.</param>
/// <param name="BytesBase64">The raw payload bytes, as base64.</param>
/// <param name="Corners">The four corners in image pixels, clockwise from the symbol's top-left, as [x, y] pairs.</param>
/// <param name="ErrorsCorrected">Codewords repaired by error correction.</param>
public sealed record ReadCode(
    string Type,
    string Name,
    string Text,
    string? Gs1Text,
    string? AddOn,
    string SymbologyIdentifier,
    string BytesBase64,
    IReadOnlyList<float[]> Corners,
    int ErrorsCorrected)
{
    internal static ReadCode From(BarcodeResult r) => new(
        FormatCatalog.Id(r.Type),
        FormatCatalog.DisplayName(r.Type),
        r.Text,
        r.Gs1Text,
        r.AddOn,
        r.SymbologyIdentifier,
        Convert.ToBase64String(r.Bytes),
        r.Corners.Select(c => new[] { c.X, c.Y }).ToList(),
        r.ErrorsCorrected);
}
