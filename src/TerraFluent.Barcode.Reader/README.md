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
| Data Matrix | ECC 200, all 30 sizes, every encodation, ECI, GS1, any rotation, mirrored |
| PDF417 | All sizes and levels, text/byte/numeric compaction, ECI, any rotation, several per image |
| Micro QR, rMQR | M1-M4 and all 32 rMQR sizes, error correction, any rotation, mirrored |
| MaxiCode | Modes 2-6, structured carrier message, error correction, any rotation, mirrored |
| Aztec | Compact and full-range up to 32 layers, ECI, GS1, any rotation, mirrored |
| Code 128, GS1-128 | Code sets A/B/C, FNC1 (GS1) and FNC4 (extended ASCII) |
| Code 39 | Optional modulo 43 check character and Full ASCII |
| EAN-13, UPC-A, EAN-8 | Check digit verified; EAN-2 and EAN-5 add-ons |
| ITF, ITF-14 | 6 or more digits; ITF-14 when 14 digits with a valid check digit |
| Codabar | Start and stop characters removed unless you ask to keep them |
| GS1 DataBar | Omnidirectional, Limited and Expanded (every encodation method) |
| USPS Intelligent Mail | Tracking and routing code, CRC verified, any angle |

Linear barcodes are read at any angle, either way up.

## Input

- **PNG and JPEG files**: PNG in any colour type and bit depth, interlaced or not; JPEG baseline or
  progressive, greyscale, YCbCr, RGB or CMYK. `Read(byte[])`, `Read(Stream)`, `ReadFile(path)`, or
  `BarcodeImage.Decode(...)`.
- **Raw pixels** from any imaging library or camera (gray, RGB, BGR, RGBA or BGRA, with any row
  stride): `BarcodeImage.FromPixels(pixels, width, height, format, stride)`. Use this for GIF, WebP
  and other formats.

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
`SymbologyIdentifier` (such as `]Q1` or `]C1`), `IsGs1` and `Gs1Text` (such as `(01)09506000134352(10)ABC`),
the EAN `AddOn`, the four `Corners` in the image, `ErrorsCorrected`, and for QR codes the `QrVersion`
and `QrErrorCorrection` level (Micro QR and rMQR too).

## Scope

Generated codes, screenshots and scans, and camera photos taken at an angle, slightly blurred and
unevenly lit (use `TryHarder` for shadows and gradients). Not read: stacked GS1 DataBar, rMQR Kanji
segments and MaxiCode ECI character sets. All decoders are written from the ISO, AIM, GS1 and USPS
specifications; the package is MIT licensed.

Documentation: [terrafluent.dev/docs/barcode](https://terrafluent.dev/docs/barcode/reading/).
