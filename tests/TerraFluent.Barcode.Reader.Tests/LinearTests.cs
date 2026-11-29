namespace TerraFluent.Barcode.Reader.Tests;

public class LinearTests
{
    public static TheoryData<BarcodeType, string, string> Samples => new()
    {
        { BarcodeType.Code128, "Code 128: mixed Case + 0123456789", "Code 128: mixed Case + 0123456789" },
        { BarcodeType.Code128, "1234567890", "1234567890" },
        { BarcodeType.Code128, "\tTAB\u0001ctrl\u001Fend", "\tTAB\u0001ctrl\u001Fend" },
        { BarcodeType.Code128, "x", "x" },
        { BarcodeType.Code39, "CODE-39 $/+%.", "CODE-39 $/+%." },
        { BarcodeType.Ean13, "4006381333931", "4006381333931" },
        { BarcodeType.Ean13, "978030640615", "9780306406157" },
        { BarcodeType.Ean8, "9638507", "96385074" },
        { BarcodeType.UpcA, "03600029145", "036000291452" },
        { BarcodeType.Itf, "123456", "123456" },
        { BarcodeType.Itf, "00012345678905", "00012345678905" },
        { BarcodeType.Itf14, "1540014128876", "15400141288763" },
        { BarcodeType.Codabar, "31117013206375", "31117013206375" },
        { BarcodeType.Codabar, "B$12:34/56.78+90D", "$12:34/56.78+90" },
    };

    private static BarcodeResult Read(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options);
        Assert.True(result is not null, "No barcode found.");
        return result!;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsGeneratedBarcodes(BarcodeType type, string value, string expected)
    {
        var result = Read(ImageHelper.Png(Barcodes.Create(type, value)));
        // A 14-digit ITF with a valid GS1 check digit is indistinguishable from ITF-14.
        var expectedType = type == BarcodeType.Itf && expected.Length == 14 ? BarcodeType.Itf14 : type;
        Assert.Equal(expectedType, result.Type);
        Assert.Equal(expected, result.Text);
        Assert.Equal(4, result.Corners.Count);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsEveryOrientation(BarcodeType type, string value, string expected)
    {
        var image = ImageHelper.Png(Barcodes.Create(type, value));
        for (var turns = 1; turns < 4; turns++)
        {
            Assert.Equal(expected, Read(ImageHelper.Rotate90(image, turns)).Text);
        }
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsAtAnyAngle(BarcodeType type, string value, string expected)
    {
        var image = ImageHelper.Png(Barcodes.Create(type, value).ModuleSize(3).Height(120));
        foreach (var degrees in new[] { 10, 33, 45, 72, 110, 160, 215, 300 })
        {
            Assert.Equal(expected, Read(ImageHelper.Rotate(image, degrees)).Text);
        }
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsWithHumanReadableText(BarcodeType type, string value, string expected)
    {
        Assert.Equal(expected, Read(ImageHelper.Png(Barcodes.Create(type, value).HumanReadableText())).Text);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsThinAndResampledBars(BarcodeType type, string value, string expected)
    {
        Assert.Equal(expected, Read(ImageHelper.Png(Barcodes.Create(type, value).ModuleSize(1))).Text);
        Assert.Equal(expected, Read(ImageHelper.Scale(ImageHelper.Png(Barcodes.Create(type, value).ModuleSize(3)), 1.37)).Text);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsNoisyUnevenlyLitImagesWhenTryingHarder(BarcodeType type, string value, string expected)
    {
        var image = ImageHelper.Noise(ImageHelper.Lighting(ImageHelper.Png(Barcodes.Create(type, value).ModuleSize(3)), 40, 210, 120), 20);
        Assert.Equal(expected, Read(image, new BarcodeReaderOptions { TryHarder = true }).Text);
    }

    [Fact]
    public void ReadsGs1128()
    {
        var result = Read(ImageHelper.Png(Barcodes.Gs1Code128("(01)09501101530003(10)ABC123(17)251231")));
        Assert.Equal(BarcodeType.Gs1Code128, result.Type);
        Assert.True(result.IsGs1);
        Assert.Equal("]C1", result.SymbologyIdentifier);
        Assert.Equal("0109501101530003" + "10ABC123\u001D" + "17251231", result.Text);
    }

    [Fact]
    public void Code128FormatAlsoFindsGs1128()
    {
        var options = new BarcodeReaderOptions { Formats = new[] { BarcodeType.Code128 } };
        Assert.Equal(BarcodeType.Gs1Code128, Read(ImageHelper.Png(Barcodes.Gs1Code128("(00)123456789012345675")), options).Type);
    }

    [Fact]
    public void Code39ChecksumIsVerifiedAndRemoved()
    {
        var image = ImageHelper.Png(Barcodes.Code39("ABC123").WithChecksum());
        Assert.Equal("ABC123$", Read(image).Text); // without the option the check character is data
        var checkedResult = Read(image, new BarcodeReaderOptions { Code39Checksum = true });
        Assert.Equal("ABC123", checkedResult.Text);
        Assert.Equal("]A3", checkedResult.SymbologyIdentifier);

        // A symbol without a valid check character is rejected when one is required.
        Assert.Null(BarcodeReader.Read(ImageHelper.Png(Barcodes.Code39("ABC124")), new BarcodeReaderOptions { Code39Checksum = true }));
    }

    [Fact]
    public void Code39FullAscii()
    {
        var image = ImageHelper.Png(Barcodes.Code39("Full ASCII: a+b=c!").FullAscii());
        var result = Read(image, new BarcodeReaderOptions { Code39FullAscii = true });
        Assert.Equal("Full ASCII: a+b=c!", result.Text);
        Assert.Equal("]A4", result.SymbologyIdentifier);
    }

    [Fact]
    public void CodabarStartStopCanBeKept()
    {
        var image = ImageHelper.Png(Barcodes.Codabar("C1234D"));
        Assert.Equal("1234", Read(image).Text);
        Assert.Equal("C1234D", Read(image, new BarcodeReaderOptions { CodabarStartStop = true }).Text);
    }

    [Fact]
    public void UpcAIsEan13WhenOnlyEan13IsWanted()
    {
        var image = ImageHelper.Png(Barcodes.UpcA("036000291452"));
        var result = Read(image, new BarcodeReaderOptions { Formats = new[] { BarcodeType.Ean13 } });
        Assert.Equal(BarcodeType.Ean13, result.Type);
        Assert.Equal("0036000291452", result.Text);
    }

    [Fact]
    public void FormatsFilterExcludesOthers()
    {
        var image = ImageHelper.Png(Barcodes.Code128("Only Code 128"));
        Assert.Null(BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = new[] { BarcodeType.QrCode, BarcodeType.Code39 } }));
    }

    [Fact]
    public void ReadAllFindsBarcodesSideBySideAndAQrCode()
    {
        var a = ImageHelper.Png(Barcodes.Ean13("4006381333931"));
        var b = ImageHelper.Png(Barcodes.Code128("SECOND"));
        var c = ImageHelper.Png(Barcodes.QrCode("third"));
        var width = a.Width + b.Width + c.Width + 60;
        var height = Math.Max(a.Height, c.Height) + 40;
        var canvas = Enumerable.Repeat((byte)255, width * height).ToArray();
        var x = 20;
        foreach (var part in new[] { a, b, c })
        {
            for (var y = 0; y < part.Height; y++) Buffer.BlockCopy(part.Luminance, y * part.Width, canvas, (y + 20) * width + x, part.Width);
            x += part.Width + 10;
        }

        var results = BarcodeReader.ReadAll(BarcodeImage.FromPixels(canvas, width, height, BarcodePixelFormat.Gray8));
        Assert.Contains(results, r => r.Type == BarcodeType.Ean13 && r.Text == "4006381333931");
        Assert.Contains(results, r => r.Type == BarcodeType.Code128 && r.Text == "SECOND");
        Assert.Contains(results, r => r.Type == BarcodeType.QrCode && r.Text == "third");
        Assert.Equal(3, results.Count);
    }

    [Fact]
    public void CornersCoverTheBars()
    {
        // Code 128, module size 2, quiet zone 10 modules: bars start at x = 20.
        var builder = Barcodes.Code128("CORNERS");
        var image = ImageHelper.Png(builder);
        var result = Read(image);
        Assert.InRange(result.Corners[0].X, 19, 21);
        Assert.InRange(result.Corners[1].X, image.Width - 21, image.Width - 19);
        Assert.True(result.Corners[2].Y > result.Corners[1].Y);
    }

    [Fact]
    public void BlankAndNoiseImagesHaveNoCodes()
    {
        var blank = BarcodeImage.FromPixels(Enumerable.Repeat((byte)255, 300 * 200).ToArray(), 300, 200, BarcodePixelFormat.Gray8);
        Assert.Null(BarcodeReader.Read(blank, new BarcodeReaderOptions { TryHarder = true }));

        var random = new Random(11);
        for (var i = 0; i < 5; i++)
        {
            var noise = new byte[400 * 300];
            random.NextBytes(noise);
            Assert.Empty(BarcodeReader.ReadAll(BarcodeImage.FromPixels(noise, 400, 300, BarcodePixelFormat.Gray8), new BarcodeReaderOptions { TryHarder = true }));
        }
    }
}
