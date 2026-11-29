namespace TerraFluent.Barcode.Reader.Tests;

public class MaxiCodeTests
{
    private static readonly BarcodeReaderOptions MaxiCodeOnly = new() { Formats = new[] { BarcodeType.MaxiCode } };

    private static BarcodeResult ReadMaxiCode(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? MaxiCodeOnly);
        Assert.True(result is not null, "No MaxiCode found.");
        Assert.Equal(BarcodeType.MaxiCode, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("MaxiCode mode 4 test")]
    [InlineData("lower case and UPPER CASE, digits 0123456789 and 1234567890123456789")]
    [InlineData("Latin-1: Àéÿ£ and control \u001d\u001e")]
    [InlineData("Sets C D E: ÀÁÂ àáâ \u0001\u0002 ª¬ ¡¨ «")]
    [InlineData("A")]
    public void ReadsMode4(string value)
    {
        var result = ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode(value)));
        Assert.Equal(value, result.Text);
        Assert.Equal("]U0", result.SymbologyIdentifier);
        Assert.Equal(0, result.ErrorsCorrected);
    }

    [Fact]
    public void ReadsLongestMessages()
    {
        var value = string.Concat(Enumerable.Range(0, 93).Select(i => (char)('A' + i % 26)));
        Assert.Equal(value, ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode(value))).Text);
        var digits = string.Concat(Enumerable.Range(0, 138).Select(i => (char)('0' + i % 10)));
        Assert.Equal(digits, ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode(digits))).Text);
    }

    [Fact]
    public void ReadsMode5()
    {
        Assert.Equal("Enhanced error correction", ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode("Enhanced error correction").MaxiCodeMode(5))).Text);
    }

    [Fact]
    public void ReadsStructuredNumericPostcode()
    {
        var message = "[)>\u001e01\u001d961Z00004951\u001dUPSN\u001d06X610\u001d159\u001d1234567\u001d1/1\u001d\u001dY\u001d634 ALPHA DR\u001dPITTSBURGH\u001dPA\u001e\u0004";
        var result = ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode("152382802", 840, 1, message)));
        Assert.Equal("[)>\u001e01\u001d96152382802\u001d840\u001d001\u001d1Z00004951\u001dUPSN\u001d06X610\u001d159\u001d1234567\u001d1/1\u001d\u001dY\u001d634 ALPHA DR\u001dPITTSBURGH\u001dPA\u001e\u0004", result.Text);
        Assert.Equal("]U1", result.SymbologyIdentifier);
    }

    [Fact]
    public void ReadsStructuredAlphanumericPostcode()
    {
        var result = ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode("B1050", 56, 999, "Parcel 42")));
        Assert.Equal("B1050 \u001d056\u001d999\u001dParcel 42", result.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int quarterTurns)
    {
        var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.MaxiCode("Turned MaxiCode")), quarterTurns);
        Assert.Equal("Turned MaxiCode", ReadMaxiCode(image).Text);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(-33)]
    [InlineData(45)]
    [InlineData(170)]
    public void ReadsAtAnyAngle(double degrees)
    {
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.MaxiCode("Rotated MaxiCode")), degrees);
        Assert.Equal("Rotated MaxiCode", ReadMaxiCode(image).Text);
    }

    [Fact]
    public void ReadsMirrored()
    {
        var image = ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.MaxiCode("Mirrored MaxiCode")));
        Assert.Equal("Mirrored MaxiCode", ReadMaxiCode(image).Text);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    public void ReadsModuleSizes(int module)
    {
        Assert.Equal("Size " + module, ReadMaxiCode(ImageHelper.Png(Barcodes.MaxiCode("Size " + module).ModuleSize(module))).Text);
    }

    [Fact]
    public void ReadsScaledWithNoiseAndJpeg()
    {
        var noisy = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.MaxiCode("Noisy MaxiCode")), 1.3), 40);
        Assert.Equal("Noisy MaxiCode", ReadMaxiCode(noisy).Text);
        Assert.Equal("JPEG MaxiCode", ReadMaxiCode(BarcodeImage.Decode(Barcodes.MaxiCode("JPEG MaxiCode").ToJpeg())).Text);
    }

    [Fact]
    public void CorrectsDamage()
    {
        var image = ImageHelper.Png(Barcodes.MaxiCode("Damaged MaxiCode").MaxiCodeMode(5));
        var pixels = image.Luminance.ToArray();
        for (var y = 0; y < image.Height / 8; y++)
        {
            for (var x = 0; x < image.Width / 2; x++) pixels[y * image.Width + x] = 255;
        }

        var result = ReadMaxiCode(BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8));
        Assert.Equal("Damaged MaxiCode", result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Fact]
    public void ReadsWithDefaultOptions()
    {
        Assert.Equal(BarcodeType.MaxiCode, BarcodeReader.Read(Barcodes.MaxiCode("Default options").ToPng())!.Type);
    }
}
