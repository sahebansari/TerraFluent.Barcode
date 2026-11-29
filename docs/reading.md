# Reading barcodes

`TerraFluent.Barcode.Reader` is a separate package that reads barcodes and QR codes from images. Like
the library, it has no third-party dependencies, targets .NET Standard 2.0 and .NET 10, and is MIT
licensed. Its decoders are written from the ISO and AIM specifications.

```shell
dotnet add package TerraFluent.Barcode.Reader
```

## Read a file

```csharp
using TerraFluent.Barcode;
using TerraFluent.Barcode.Reader;

BarcodeResult? result = BarcodeReader.ReadFile("label.png");
Console.WriteLine(result is null ? "No code found" : $"{result.Type}: {result.Text}");
```

`Read` returns the first code it finds, or `null`. `ReadAll` returns every code in the image (an
empty list if there are none). Both take a PNG or JPEG file as a `byte[]`, a `Stream` or a `BarcodeImage`, and
`ReadFile` takes a path. All of them are thread-safe.

A round trip with the library:

```csharp
byte[] png = Barcodes.QrCode("https://terrafluent.dev").ToPng();
string? text = BarcodeReader.Read(png)?.Text;   // "https://terrafluent.dev"
```

## Supported formats

| Format | `BarcodeType` | What is read |
| --- | --- | --- |
| QR code | `QrCode` | Versions 1-40 at every error-correction level, with Reed-Solomon correction; numeric, alphanumeric, byte and Kanji segments; ECI character sets; GS1 (FNC1); structured append headers are skipped and each symbol is read on its own. Found at any rotation, and mirrored. |
| Data Matrix | `DataMatrix` | ECC 200, all 24 square and 6 rectangular sizes, with Reed-Solomon correction; ASCII, C40, Text, X12, EDIFACT and Base 256 encodation; ECI; GS1 (FNC1); macros 05 and 06; structured append headers are skipped. Found at any rotation, and mirrored. |
| PDF417 | `Pdf417` | 1-30 columns, 3-90 rows, error-correction levels 0-8, with Reed-Solomon correction (missing codewords count as erasures); text, byte and numeric compaction; ECI. A Macro PDF417 control block is not part of the text. Found at any rotation. |
| Aztec | `Aztec` | Compact (1-4 layers) and full-range (up to 32 layers), with Reed-Solomon correction of the data and the mode message; all character modes, Binary Shift, ECI and GS1 (FNC1). Found at any rotation, and mirrored. |
| Code 128 | `Code128`, `Gs1Code128` | Code sets A, B and C, shift, FNC1 and FNC4 (extended ASCII). A leading FNC1 makes it GS1-128. |
| Code 39 | `Code39` | The 43-character set; optional mod 43 check character and Full ASCII (see options). |
| EAN-13, UPC-A | `Ean13`, `UpcA` | 13 digits, check digit verified. An EAN-13 starting with 0 is reported as a 12-digit UPC-A. EAN-2 and EAN-5 add-ons are read into `AddOn`. |
| EAN-8 | `Ean8` | 8 digits, check digit verified. |
| ITF | `Itf`, `Itf14` | 6 or more digits. 14 digits with a valid GS1 check digit are reported as ITF-14. |
| Codabar | `Codabar` | Digits and `- $ : / . +`; the start and stop characters are removed unless you keep them. |

Linear barcodes are scanned along rows and columns in both directions first. If that finds nothing,
the reader works out which directions cross the bars in the image and scans along those, so a
barcode at any angle is found; `TryHarder` adds a fan of angles 10 degrees apart.

## Images

PNG and JPEG files are decoded by the package itself. PNG: every colour type and bit depth, interlaced
or not, with transparent pixels treated as white. JPEG: baseline and progressive, greyscale, YCbCr,
RGB, CMYK and YCCK, any chroma subsampling, with restart markers (lossless and arithmetic-coded JPEG,
which are rare, are not supported). For other formats, decode the image with the library you already
use and pass the pixels:

```csharp
// For example, from SkiaSharp:
using SKBitmap bitmap = SKBitmap.Decode("photo.webp");
var image = BarcodeImage.FromPixels(bitmap.Bytes, bitmap.Width, bitmap.Height,
    BarcodePixelFormat.Bgra32, bitmap.RowBytes);
BarcodeResult? result = BarcodeReader.Read(image);
```

`BarcodePixelFormat` covers `Gray8`, `Rgb24`, `Bgr24`, `Rgba32` and `Bgra32`, with any row stride.
GIF, BMP, TIFF and WebP files passed to `Read(byte[])` throw `NotSupportedException` with a pointer to
`FromPixels`; other data throws `ArgumentException`.

## Options

```csharp
var options = new BarcodeReaderOptions
{
    Formats = new[] { BarcodeType.QrCode },  // only look for these
    TryHarder = true,
};
BarcodeResult? result = BarcodeReader.Read(png, options);
```

| Option | Default | Effect |
| --- | --- | --- |
| `Formats` | all supported | The formats to look for. Fewer is faster and rules out misreads. `Code128` also finds `Gs1Code128`, `Itf` also finds `Itf14`, and `Ean13` also finds `UpcA` (then reported as a 13-digit EAN-13). |
| `TryHarder` | `false` | Scans every row and column and more angles, adds a thresholding pass that copes with shadows and gradients, and looks for inverted codes. Slower on large images. |
| `TryInverted` | `false` | Also looks for light-on-dark codes. |
| `Code39Checksum` | `false` | Requires a mod 43 check character, verifies it and removes it from the text. |
| `Code39FullAscii` | `false` | Reads Code 39 as Full ASCII (`+A` as `a`, `/A` as `!`). Off by default because plain Code 39 such as `A+B` would change. |
| `CodabarStartStop` | `false` | Keeps the Codabar start and stop characters (`A1234B` instead of `1234`). |
| `MaxImagePixels` | 64 MP | Larger images throw `ArgumentException`. |

## Results

| Property | Meaning |
| --- | --- |
| `Type` | The format. |
| `Text` | The decoded text. In GS1 data the separator between variable-length fields is U+001D (GS). |
| `Bytes` | The payload before character-set decoding; use it for binary QR content. |
| `SymbologyIdentifier` | The AIM identifier a scanner would prefix (ISO/IEC 15424), such as `]Q1` (QR), `]Q3` (GS1 QR), `]d2` (GS1 Data Matrix), `]L2` (PDF417), `]z0` (Aztec), `]C1` (GS1-128), `]E0` (EAN-13) or `]E3` (EAN-13 with an add-on). |
| `IsGs1` | Whether the data is a GS1 element string. |
| `Gs1Text` | GS1 data in human-readable form, such as `(01)09506000134352(10)ABC123`; `null` for other data. |
| `AddOn` | The digits of an EAN-2 or EAN-5 add-on after an EAN-13 or UPC-A, or `null`. `Text` holds the main code. |
| `Corners` | The four corners in image pixels, clockwise from the symbol's own top-left corner. For linear barcodes, the corners of the scanned part of the bars. |
| `QrVersion`, `QrErrorCorrection` | QR code version (1-40) and error-correction level. |
| `ErrorsCorrected` | Codewords repaired by error correction; 0 for a clean read. |

QR, Data Matrix, PDF417 and Aztec byte data without an ECI are read as UTF-8 when they are valid UTF-8, and as ISO-8859-1
otherwise. ECI character sets other than UTF-8, UTF-16, ASCII and ISO-8859-1, and QR Kanji mode,
need the runtime's code pages: they are built into .NET Framework; on .NET, call
`Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` once at startup.

## Scope and what comes next

This release is built for clean images: generated codes, screenshots, scans, and evenly lit photos
taken square-on, including resampled ones and ones turned to any angle. The tests read every QR
version and level, every Data Matrix size and Aztec layer count, codes drawn by an independent
encoder (ZXing.Net), styled QR codes from this library, damaged codes, JPEG files, and noisy, unevenly
lit images with `TryHarder`. `ReadAll` finds every QR code, Data Matrix and Aztec code in an image, but only one PDF417 symbol.

Planned next: camera photos with strong perspective and blur, several PDF417 symbols in one image,
Micro QR, rMQR, MaxiCode, GS1 DataBar and USPS Intelligent Mail, and a `read_barcode` tool in the MCP
server.
