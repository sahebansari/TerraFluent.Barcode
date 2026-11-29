using BenchmarkDotNet.Attributes;
using TerraFluent.Barcode.Reader;

namespace TerraFluent.Barcode.Benchmarks;

/// <summary>
/// Reading a code back with TerraFluent.Barcode.Reader, from the PNG and JPEG files the library
/// writes. The time includes decoding the image file.
/// </summary>
[MemoryDiagnoser]
public class ReaderBenchmarks
{
    private byte[] png = [];
    private byte[] jpeg = [];
    private BarcodeReaderOptions onlyThisFormat = new();

    [Params("Code128", "Ean13", "QrSmall", "DataMatrix", "Pdf417", "Aztec")]
    public string Kind { get; set; } = "Code128";

    [GlobalSetup]
    public void Setup()
    {
        var builder = Samples.Create(Kind);
        png = builder.ToPng();
        jpeg = builder.ToJpeg();
        onlyThisFormat = new BarcodeReaderOptions { Formats = [builder.Type] };
    }

    [Benchmark]
    public BarcodeResult? ReadPng() => BarcodeReader.Read(png);

    [Benchmark]
    public BarcodeResult? ReadJpeg() => BarcodeReader.Read(jpeg);

    [Benchmark]
    public BarcodeResult? ReadPngOneFormat() => BarcodeReader.Read(png, onlyThisFormat);
}
