# Changelog

All notable changes to this project are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

## [Unreleased]

## [1.6.0] - 2027-01-01

### Changed

- An invalid value now throws `ArgumentException` from the `Barcodes` method itself, as the
  documentation says, instead of when the barcode is rendered. This applies to Code 128, GS1-128,
  EAN-13, EAN-8, UPC-A, ITF-14, Codabar, GS1 DataBar, Intelligent Mail and MaxiCode with a postal
  code. Code 39, Interleaved 2 of 5 and the other 2D codes are still checked when rendering, because
  options set later decide which values are valid. Code that creates a builder outside its `try`
  block and only renders inside it should move the creation inside.

## [1.5.0] - 2026-11-29

### Added

- New package `TerraFluent.Barcode.Reader` (.NET Standard 2.0 and .NET 10, MIT, no dependencies
  beyond TerraFluent.Barcode) that reads codes from images, with decoders written from the
  specifications:
  - QR codes: versions 1-40, all error-correction levels with Reed-Solomon correction, numeric,
    alphanumeric, byte and Kanji segments, ECI, GS1 (FNC1), any rotation, mirrored codes.
  - Data Matrix ECC 200: all 30 sizes, every encodation (ASCII, C40, Text, X12, EDIFACT, Base 256),
    ECI, GS1, macros, any rotation, mirrored codes.
  - PDF417: all sizes and error-correction levels, text, byte and numeric compaction, ECI, any
    rotation; unreadable codewords are corrected as erasures.
  - Aztec: compact and full-range symbols up to 32 layers, all modes, Binary Shift, ECI, GS1, any
    rotation, mirrored codes.
  - Micro QR (M1-M4) and rMQR (all 32 sizes), with error correction, any rotation, mirrored codes.
  - MaxiCode modes 2 to 6, with the structured carrier message of modes 2 and 3, any rotation,
    mirrored codes.
  - Code 128 and GS1-128, Code 39 (optional check character and Full ASCII), EAN-13 and UPC-A (with
    EAN-2 and EAN-5 add-ons), EAN-8, ITF, ITF-14, Codabar, GS1 DataBar Omnidirectional, Limited and
    Expanded (every encodation method) and USPS Intelligent Mail, at any angle.
  - Camera photos: symbols seen in perspective, slightly blurred, unevenly lit and noisy.
  - `ReadAll` finds several PDF417 symbols in one image.
  - `BarcodeReader.Read`, `ReadAll` and `ReadFile` for PNG files (any colour type and bit depth,
    interlaced or not), JPEG files (baseline and progressive, greyscale, YCbCr, RGB, CMYK),
    streams and `BarcodeImage.FromPixels` buffers (gray, RGB, BGR, RGBA, BGRA).
  - `BarcodeReaderOptions`: formats to look for, `TryHarder`, `TryInverted`, Code 39 and Codabar
    options and an image size limit. `BarcodeResult` gives the text, payload bytes, AIM symbology
    identifier, GS1 flag and human-readable GS1 text, EAN add-on, corner points, corrected errors,
    and QR version and level.
- MCP server: a `read_barcode` tool that reads the codes in a PNG or JPEG image, given as base64 or
  as a file path.
- The sample app reads each PNG and JPEG it writes back with the reader, shows the result in
  `index.html`, and reads four codes from one label with `ReadAll` and `BarcodeImage.FromPixels`.
- Reader benchmarks (`ReaderBenchmarks`) and reading sections in the getting started, errors and
  limits, and performance guides.

## [1.4.0] - 2026-11-28

### Added

- New symbologies, written from their specifications and read back by an
  independent decoder in the tests (zxing-cpp; ZXing.Net as well for DataBar
  Omnidirectional and Expanded):
  - `Barcodes.MicroQrCode`: Micro QR versions M1 to M4, numeric, alphanumeric
    and Latin-1 byte segments mixed for the smallest symbol, levels L, M and Q.
  - `Barcodes.RectangularMicroQrCode`: rMQR (ISO/IEC 23941), all 32 sizes from
    7 x 43 to 17 x 139, levels M and H, UTF-8 through ECI, and
    `RectangularMicroQrHeight(rows)` to fix the height.
  - `Barcodes.Gs1DataBar` (Omnidirectional), `Barcodes.Gs1DataBarLimited` and
    `Barcodes.Gs1DataBarExpanded` (element string or AI and data pairs),
    with `(01)` human-readable text.
  - `Barcodes.IntelligentMail`: the USPS four-state barcode from a tracking
    code and routing code, checked against the USPS-B-3200 sample encoding.
- `BarcodeType.MicroQrCode`, `RectangularMicroQrCode`, `Gs1DataBar`,
  `Gs1DataBarLimited`, `Gs1DataBarExpanded` and `IntelligentMail`.
- MCP server: the new types (`microqr`, `rmqr`, `databar`, `databar-limited`,
  `databar-expanded`, `imb`) and an `rmqrHeight` option for `generate_barcode`.
- New package `TerraFluent.Barcode.AspNetCore` (.NET 10) for web apps:
  - `AddBarcodes(options)` registers `BarcodeEndpointOptions` and a singleton `IBarcodeGenerator`.
  - `MapBarcodes(pattern)` serves `GET`/`HEAD` `/barcodes/{type}.{format?}?data=...` as PNG, JPEG
    or SVG, with query options (module size, height, quiet zone, colours, text, QR error correction,
    checksum), limits on data length, option ranges and image area (4 MP by default), an allow-list
    of types, strong ETags with 304 Not Modified before rendering, configurable `Cache-Control`,
    `nosniff` and a script-blocking CSP on SVG, and 400/404 problem details for bad input.
  - `Results.Extensions.Barcode(...)` and `BarcodeBuilder.ToHttpResult(...)` return a
    `BarcodeHttpResult` for minimal APIs and MVC controllers, with an optional download file name
    and OpenAPI metadata.
  - `<barcode>` tag helper: an `img` with a `data:` URI, or inline SVG with the page's attributes
    and an accessible label.
- `QrPayload` builds the text that phone cameras act on, validated and escaped
  as each format requires, to pass to `Barcodes.QrCode` (or Data Matrix and Aztec):
  - `Wifi(ssid, password, security, hidden)` in the `WIFI:` format, with
    `WifiSecurity.Wpa`, `Wep` and `None`.
  - `Contact(ContactCard)` as a vCard 3.0, with name, organization, title,
    phones, email, website, address, birthday and note.
  - `Url`, `Email` (`mailto:` with subject and body), `Phone` (`tel:`) and
    `Sms` (`SMSTO:`).
  - `Gs1DigitalLink` from an element string or AI pairs, on GS1's resolver or
    your own domain: key qualifiers in the path in standard order, other AIs
    as query parameters, GTINs padded to 14 digits and every AI validated as
    for GS1-128.
- The ASP.NET Core endpoint accepts the same short type names as the MCP server for the
  new types (`microqr`, `rmqr`, `databar`, `databar-limited`, `databar-expanded`, `imb`,
  and `rss14`, `rss-limited`, `rss-expanded`, `usps-imb`).
- The sample app writes the new types and one QR code per `QrPayload` helper.

### Changed

- `ErrorCorrection` applies to Micro QR and rMQR as well as QR codes, and
  `BarcodeOptions.QrErrorCorrection` is used for them where the type has that level.
- Faster check-word and checksum code, with byte-identical output:
  - QR Code, Data Matrix, Aztec and MaxiCode share one Reed-Solomon encoder whose
    generator polynomials are built once per degree and kept as logarithms, so each
    step is one table lookup; check words are written straight into their
    interleaved positions instead of through per-block arrays and LINQ.
  - PDF417 builds its GF(929) generator once per level and does one modulo per step
    instead of two.
  - Adler-32 for PNG output is unrolled, and on .NET 10 sums 16 bytes at a time with SIMD.
  - The GS1 modulo 10 and Code 39 modulo 43 check characters are computed without
    substrings or LINQ.
- New `ChecksumBenchmarks` in `benchmarks/` for symbols with heavy error correction.

## [1.3.0] - 2026-11-28

### Added

- New symbologies, each read back by ZXing in the tests:
  - `Barcodes.Itf` (Interleaved 2 of 5) with an optional modulo 10 check digit
    through `WithChecksum()`, and `Barcodes.Itf14` for GTIN-14 on cartons.
  - `Barcodes.Codabar`, with start/stop characters A to D.
  - `Barcodes.Aztec`: compact and full-range symbols, UTF-8 through ECI, and
    `AztecErrorCorrection(percent)` (default 23% plus 3 check words, as
    ISO/IEC 24778 recommends).
  - `Barcodes.MaxiCode`: modes 4, 5 and 6 through `MaxiCodeMode(mode)`, and
    modes 2 and 3 (structured carrier message with postal code, country and
    service class) through `Barcodes.MaxiCode(postalCode, countryCode, serviceClass, message)`.
    MaxiCode is drawn as hexagons around its bullseye in every output format.
- `BarcodeType.Itf`, `Itf14`, `Codabar`, `Aztec` and `MaxiCode`, and
  `BarcodeOptions.ItfChecksum`, `AztecErrorCorrection` and `MaxiCodeMode` for
  `IBarcodeGenerator`.
- `BarcodeMatrix.IsHexagonal`, `BarcodeBuilder.DefaultMaxiCodeModuleSize`,
  `Barcodes.MaxItfLength` and `Barcodes.MaxCodabarLength`.
- Human-readable text under ITF, ITF-14 and Codabar.
- New package `TerraFluent.Barcode.Mcp`: an MCP server, installed as a .NET tool
  (`terrafluent-barcode-mcp`), that lets AI assistants generate barcodes and QR
  codes. Tools: `generate_barcode`, `generate_qr_code` (styled) and
  `list_barcode_formats`. Returns PNG/JPEG image content, SVG markup, base64 or
  data URIs; image size is capped at 4 megapixels by default
  (`TERRAFLUENT_BARCODE_MCP_MAX_PIXELS`). Published with the library from the
  same release tag.

### Changed

- NuGet package project URL now points to https://terrafluent.dev/barcode/; added `dotnet` and `csharp` package tags.
- SVG output builds the document in one presized buffer and formats numbers
  without temporary strings: about half the memory per call (a large QR code
  1.06 MB to 0.51 MB). Output is unchanged.
- QR encoding packs its bit buffers (8 bits per byte instead of one `bool` per
  bit): a large QR code allocates 214 KB instead of 332 KB.
- PNG chunk checksums (CRC-32) use slicing-by-8.

## [1.2.0] - 2026-11-28

### Added

- `BarcodeBuilder.ImageSizeLimit(maxPixels)` and `BarcodeOptions.MaxImagePixels`
  lower the largest image a builder renders, for servers that take sizes from
  untrusted input.
- `benchmarks/` project (BenchmarkDotNet) for every output format.

### Changed

- QR codes encode 10 to 13 times faster: mask selection scores rows and columns
  with bit-parallel operations, and segmentation and Reed-Solomon no longer
  allocate per character. The chosen mask, and so every QR code, is unchanged.
- JPEG encoding is 7 to 19 times faster (separable DCT, shortcuts for flat
  blocks and for blocks of vertical bars). Output may differ from 1.1.0 by one
  level on a few pixels.
- Styled output (rounded modules, gradients, logos, human-readable text) renders
  2 to 3 times faster and in bands of 64 rows, so memory grows with the image
  width instead of its area: a 41-megapixel styled PNG now allocates about 7 MB
  instead of 325 MB. Pixels are unchanged.
- PNG data is compressed as it is produced and written in IDAT chunks of up to
  64 KB. `WriteTo` encodes straight into the destination stream, and `ToStream`,
  `ToBase64`, `WriteToAsync`, `Save` and `SaveAsync` no longer copy the image.
- `WriteToAsync` and `SaveAsync` check their cancellation token while encoding.

- Renamed the package, assembly, root namespace, projects and solution from
  `TerraFluent.BarCode` to `TerraFluent.Barcode`, before the first NuGet.org publish.
  Update `using TerraFluent.BarCode;` to `using TerraFluent.Barcode;`.
- Renamed the static entry class `Barcode` to `Barcodes` (for example
  `Barcodes.QrCode("...")`), so it no longer shares its namespace's name. Code in
  other `TerraFluent.*` namespaces can call it without qualifying it.
- Package description and tags now name QR code and 2D codes (Data Matrix, PDF417).

## [1.1.0] - 2026-11-27

First release published to NuGet.org. Versions 0.1.0 and 1.0.0 below were
never published; their changes are included in this release.

### Added
- New symbologies: `Barcode.Gs1Code128` (GS1-128 with FNC1 and validated
  application identifiers), `Barcode.DataMatrix` (ECC 200, square and
  rectangular) and `Barcode.Pdf417`, with `DataMatrixShape(...)`,
  `Pdf417Columns(...)` and `Pdf417ErrorCorrection(...)`.
- `HumanReadableText()` and `TextSize(px)`: digits under EAN-13, EAN-8 and
  UPC-A in their standard positions with extended guard bars, and the value
  centred under Code 128, Code 39 and GS1-128. Text is drawn from embedded
  glyph outlines, so output is identical on every platform.
- `AddOn(digits)`: EAN-2 and EAN-5 add-ons for EAN-13 and UPC-A.
- `FullAscii()`: Code 39 full ASCII extension.
- `TransparentBackground()` for PNG and SVG output.
- `SaveAsync(path)` and `SaveAsync(path, format)`.
- `IBarcodeGenerator`, `BarcodeGenerator` and `BarcodeOptions` for dependency
  injection.
- `Barcode.Gs1Code128(params (string Ai, string Data)[])` for GS1 data that
  contains parentheses.
- GS1-128 validation against the GS1 application identifier table: unknown
  AIs, wrong lengths, non-digits in numeric fields, wrong check digits and
  impossible dates (such as month 13) throw `ArgumentException`.

### Changed
- QR codes are split into numeric, alphanumeric and byte segments, so mixed
  content such as a URL followed by a long number gives a smaller code.

## 1.0.0 - 2026-11-27 (not published)

### Added
- Fancy styling, in every output format (PNG, JPEG, SVG and everything built
  on them):
  - QR codes: `ModuleStyle(QrModuleStyle.Rounded | Dots | Connected)`,
    `EyeStyle(QrEyeStyle.Rounded | Circle)` for the corner eyes, `EyeColor(...)`
    and `Logo(png, scale)` to put a PNG logo in the centre (the code switches
    to error-correction level H unless one is set explicitly).
  - Linear barcodes: `RoundedBars()` for pill-shaped bars.
  - All symbologies: `Gradient(start, end, GradientDirection.Horizontal |
    Vertical | Diagonal | Radial)`.
- Styled raster output is anti-aliased (8-bit RGB PNG); plain barcodes keep
  the 1-bit PNG and are byte-for-byte unchanged.
- Contrast check: rendering throws `InvalidOperationException` when the
  foreground, a gradient stop or the eye colour has a WCAG contrast ratio
  below 3:1 against the background. `AllowLowContrast()` opts out.
  `BarcodeColor.RelativeLuminance` and `BarcodeColor.ContrastRatio` are public.
- Size limits: `BarcodeBuilder.MaxImageDimension` (32,768 px per side) and
  `BarcodeBuilder.MaxImagePixels` (64 megapixels).
- `Barcode.MaxCode128Length` (256) and `Barcode.MaxCode39Length` (128).
- Strong-named assembly, package icon, public API tracking and XML
  documentation for every public member.

### Changed
- `AssemblyVersion` is now `1.0.0.0` and will stay at `major.0.0.0`.
- `ModuleSize`, `Height` and `QuietZone` reject values above 32,768.
- A logo requires error-correction level H (the default with a logo) or Q
  with a scale up to 0.25; lower levels throw `InvalidOperationException`
  when rendering, because those codes often failed to scan.

### Fixed
- QR codes with non-ASCII text now start with a UTF-8 ECI header. Before,
  some scanners decoded such text as ISO-8859-1 or Shift JIS.
- JPEG output wider or taller than 65,535 pixels was written with a corrupt
  header; such sizes are now rejected.
- Huge `ModuleSize`, `Height` or `QuietZone` values could allocate gigabytes
  or throw `OverflowException` / `OutOfMemoryException`; they now throw
  `ArgumentException` before any allocation.
- A QR value with an unpaired surrogate threw `EncoderFallbackException`;
  it now throws `ArgumentException`.
- The PNG logo decoder uses 64-bit arithmetic for chunk bounds, so a
  malformed chunk length cannot overflow.

### Security
- Updated the build-only `Microsoft.SourceLink.GitHub` package to 10.0.404,
  which no longer pulls `Microsoft.Build.Tasks.Git` with advisory
  GHSA-23fw-v26w-5fgq. It never shipped to consumers.

## 0.1.0 - 2026-11-27 (not published)

### Added
- Fluent entry point `Barcode` with `Code128`, `Code39`, `Ean13`, `Ean8`,
  `UpcA`, `QrCode` and `Create(BarcodeType, value)`.
- Symbologies, implemented natively with no external libraries:
  - Code 128 with automatic code set A/B/C selection (digit runs packed into
    set C, control characters via set A).
  - Code 39 with optional modulo 43 check character (`WithChecksum()`).
  - EAN-13, EAN-8 and UPC-A: pass the value without its check digit to have
    it computed, or with it to have it validated.
  - QR code model 2, versions 1-40, error-correction levels L/M/Q/H, numeric,
    alphanumeric and byte (UTF-8) modes, automatic version and mask selection.
- Output formats: PNG (1-bit indexed), baseline JPEG, SVG, `byte[]`,
  `Stream`, `WriteTo`/`WriteToAsync`, base64, `data:` URI and `Save(path)`
  with the format inferred from the extension.
- Options: `ModuleSize`, `Height`, `QuietZone`, `Foreground`/`Background`
  (`BarcodeColor` or hex), `ErrorCorrection`, `JpegQuality`.
- `Encode()` returns the raw `BarcodeMatrix` for custom renderers.
- Targets `netstandard2.0` and `net10.0` (trimming and Native AOT compatible).

[Unreleased]: https://github.com/sahebansari/TerraFluent.Barcode/compare/v1.6.0...HEAD
[1.6.0]: https://github.com/sahebansari/TerraFluent.Barcode/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/sahebansari/TerraFluent.Barcode/compare/v1.4.0...v1.5.0
[1.4.0]: https://github.com/sahebansari/TerraFluent.Barcode/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/sahebansari/TerraFluent.Barcode/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/sahebansari/TerraFluent.Barcode/releases/tag/v1.2.0
[1.1.0]: https://github.com/sahebansari/TerraFluent.Barcode/releases/tag/v1.1.0
