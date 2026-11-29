# Performance

## Writing

Typical timings on one core (.NET 10, 2.3 GHz Xeon), per call, from a new builder:

| Output | Time | Allocated |
| --- | --- | --- |
| Code 128 / EAN-13 PNG | about 25 µs | about 70 KB |
| QR code (URL) PNG | about 0.1 ms | about 80 KB |
| QR code (URL) JPEG | about 0.3 ms | about 55 KB |
| Code 128 with human-readable text, PNG | about 1 ms | about 250 KB |
| Styled QR code (rounded, gradient) PNG | about 1.5 ms | about 150 KB |

Tips:

- **Reuse a builder for several formats.** The value is encoded once per builder.
- **Prefer `WriteTo` and `WriteToAsync`** for responses and files: they write straight into the
  destination stream.
- **Plain codes are cheapest.** Styles and text add anti-aliased drawing; a plain code is written as
  a 1-bit PNG.

## Reading

Typical timings for `TerraFluent.Barcode.Reader` reading one PNG written by the library (.NET 10,
Release build, 2.1 GHz Xeon), including decoding the image:

| Code | All formats (default) | `Formats` set to the one type |
| --- | --- | --- |
| QR code (URL) | about 0.5 ms | about 0.5 ms |
| EAN-13 | about 4.5 ms | about 0.5 ms |
| Code 128 | about 6 ms | about 2 ms |
| Data Matrix (200 characters) | about 6.5 ms | about 6.5 ms |
| Aztec (200 characters) | about 10 ms | about 2.5 ms |
| PDF417 (200 characters) | about 26 ms | about 4 ms |

A JPEG of the same code takes about as long as the PNG.

Tips:

- **Set `Formats` to the types you expect.** With every format enabled, the reader also runs the
  searches for the other formats, which is most of the time for linear codes, Aztec and PDF417.
  A QR code costs the same either way.
- **Leave `TryHarder` off** unless images are photos with shadows, strong tilt or light-on-dark codes;
  it scans many more lines and angles.
- **Crop and shrink large photos** if you can. Time grows with the image area.

## Measuring

The repository's `benchmarks/` project measures these numbers with BenchmarkDotNet:

```shell
dotnet run -c Release --project benchmarks/TerraFluent.Barcode.Benchmarks -- --filter '*'
dotnet run -c Release --project benchmarks/TerraFluent.Barcode.Benchmarks -- --filter '*Reader*'
```

Always measure a Release build: Debug builds of the reader are several times slower.
