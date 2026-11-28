# TerraFluent.Barcode.Reader

Reads barcodes and QR codes from images, with no third-party dependencies. It is the companion to
[TerraFluent.Barcode](https://www.nuget.org/packages/TerraFluent.Barcode), which writes them.
It targets .NET Standard 2.0 (so .NET Framework 4.6.1+ and every modern .NET) and .NET 10,
and is trimming- and AOT-friendly.

```shell
dotnet add package TerraFluent.Barcode.Reader
```

```csharp
using TerraFluent.Barcode;
using TerraFluent.Barcode.Reader;

BarcodeResult? result = BarcodeReader.ReadFile("label.png");
if (result is not null)
{
    Console.WriteLine($"{result.Type}: {result.Text}");   // QrCode: https://example.com
}
```

## Formats

| Format | Notes |
| --- | --- |
| QR code | Versions 1-40, levels L/M/Q/H, Reed-Solomon error correction, numeric/alphanumeric/byte/Kanji modes, ECI, GS1 (FNC1), any rotation, mirrored |
| Code 128, GS1-128 | Code sets A/B/C, FNC1 (GS1) and FNC4 (extended ASCII) |
| Code 39 | Optional modulo 43 check character and Full ASCII |
| EAN-13, UPC-A, EAN-8 | Check digit verified |
| ITF, ITF-14 | 6 or more digits; ITF-14 when 14 digits with a valid check digit |
| Codabar | Start and stop characters removed unless you ask to keep them |

Linear barcodes are read horizontally or vertically, either way up.

## Input

- **PNG files**, any colour type and bit depth, interlaced or not: `Read(byte[])`, `Read(Stream)`,
  `ReadFile(path)`, or `BarcodeImage.Decode(...)`.
- **Raw pixels** from any imaging library or camera (gray, RGB, BGR, RGBA or BGRA, with any row
  stride): `BarcodeImage.FromPixels(pixels, width, height, format, stride)`. Use this for JPEG and
  other formats until the reader decodes them itself.

## Options

```csharp
var options = new BarcodeReaderOptions
{
    Formats = new[] { BarcodeType.QrCode, BarcodeType.Ean13 },  // faster, and no misreads as other formats
    TryHarder = true,        // every scan line, a lighting-tolerant threshold, and inverted codes
    TryInverted = true,      // light-on-dark codes
    Code39Checksum = true,   // require, check and remove the mod 43 character
};
IReadOnlyList<BarcodeResult> all = BarcodeReader.ReadAll(image, options);
```

Each `BarcodeResult` has the `Type`, the `Text`, the payload `Bytes` (for binary QR content), the AIM
`SymbologyIdentifier` (such as `]Q1` or `]C1`), `IsGs1`, the four `Corners` in the image, and for QR
codes the `QrVersion`, `QrErrorCorrection` level and `ErrorsCorrected`.

## Scope

This release targets clean images: generated codes, screenshots, scans and evenly lit photos taken
square-on. Planned next: JPEG decoding, Data Matrix, PDF417 and Aztec, then camera photos with
perspective and blur, and the remaining formats. All decoders are written from the ISO and AIM
specifications; the package is MIT licensed.

Documentation: [terrafluent.dev/docs/barcode](https://terrafluent.dev/docs/barcode/reading/).
