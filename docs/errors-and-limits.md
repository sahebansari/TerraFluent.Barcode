# Errors, limits and thread safety

## Errors

- **An invalid value or setting** throws `ArgumentException`, or one of its subclasses
  `ArgumentNullException` and `ArgumentOutOfRangeException`, with a message that says what was
  wrong, for example `Invalid EAN-13 check digit: '8' should be '7'.` Invalid hex colours throw
  `FormatException`.
- **Options that cannot be combined** throw `InvalidOperationException`: an option for another
  symbology (such as `Height` on a QR code) when it is set, and, when rendering, a logo with too
  little error correction, colours with too little contrast, or JPEG output with a transparent
  background.

### When values are checked

For Code 128, GS1-128, EAN-13, EAN-8, UPC-A, ITF-14, Codabar, GS1 DataBar, Intelligent Mail and
MaxiCode with a postal code, the value is checked when you call the `Barcodes` method, so you can
validate user input by building the code before you store it:

```csharp
try
{
    Barcodes.Ean13(input);
}
catch (ArgumentException ex)
{
    ModelState.AddModelError(nameof(input), ex.Message);
}
```

For Code 39, Interleaved 2 of 5 and the other 2D codes, options decide which values are valid: lower
case needs `FullAscii()`, for example, and a QR code holds more at a lower error-correction level.
Those values are checked when you render. To check one earlier, set the options and call `Encode()`:

```csharp
Barcodes.Code39(input).FullAscii().Encode();
```

## Image size limits

Images are limited to 32,768 pixels per side (`BarcodeBuilder.MaxImageDimension`) and 64 megapixels
in total (`BarcodeBuilder.MaxImagePixels`).

When the module size, height or value come from untrusted input, lower the area limit with
`ImageSizeLimit(pixels)`, or `BarcodeOptions.MaxImagePixels` for the generator:

```csharp
Barcodes.QrCode(userText).ModuleSize(userModuleSize).ImageSizeLimit(4_000_000).ToPng();
```

Images are rendered a band of rows at a time, so memory grows with the image width, not its area.
CPU time and output size still grow with the area.

## Contrast check

Foreground, gradient and eye colours need a WCAG contrast ratio of at least 3:1 against the
background. Light-on-dark codes are allowed. Call `AllowLowContrast()` to turn the check off for
codes you have tested.

## Reading

`TerraFluent.Barcode.Reader` reports a missing code as a result, not an exception: `Read` and
`ReadFile` return `null`, and `ReadAll` returns an empty list. It throws only for input it cannot
use:

- **A file that is not an image it decodes** throws `ArgumentException`, for example
  `The data is not a PNG or JPEG image.` or `The JPEG file is truncated or corrupt.` GIF, BMP, TIFF
  and WebP files throw `NotSupportedException`; decode them yourself and pass the pixels to
  `BarcodeImage.FromPixels`.
- **An image over the size limit** throws `ArgumentException`. The limit is 64 megapixels; lower
  `BarcodeReaderOptions.MaxImagePixels` when images come from untrusted uploads, so a small file
  that claims huge dimensions is refused before its pixels are allocated.
- **Pixel buffers** passed to `FromPixels` throw `ArgumentOutOfRangeException` for a width, height or
  stride that does not fit the buffer.

```csharp
try
{
    BarcodeResult? result = BarcodeReader.Read(upload, new BarcodeReaderOptions { MaxImagePixels = 16_000_000 });
}
catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
{
    ModelState.AddModelError(nameof(upload), ex.Message);
}
```

## Thread safety

- The static `Barcodes` methods and `BarcodeGenerator` are thread-safe.
- Configure a `BarcodeBuilder` on one thread. After that, its output methods can be called
  concurrently.
- `WriteToAsync` and `SaveAsync` encode on the calling thread and then write asynchronously; their
  cancellation token is also checked while encoding.
- `BarcodeReader` methods are thread-safe, and one `BarcodeReaderOptions` can be shared by every
  thread as long as nothing changes it.
