namespace TerraFluent.Barcode.Reader.Tests;

public class IntelligentMailTests
{
    private static readonly BarcodeReaderOptions ImbOnly = new() { Formats = new[] { BarcodeType.IntelligentMail } };

    private static BarcodeResult ReadImb(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? ImbOnly);
        Assert.True(result is not null, "No Intelligent Mail barcode found.");
        Assert.Equal(BarcodeType.IntelligentMail, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("01234567094987654321", "")]
    [InlineData("01234567094987654321", "01234")]
    [InlineData("01234567094987654321", "012345678")]
    [InlineData("01234567094987654321", "01234567891")]
    [InlineData("00000000000000000000", "")]
    [InlineData("94999999999999999999", "99999999999")]
    public void ReadsTrackingAndRouting(string tracking, string routing)
    {
        var result = ReadImb(ImageHelper.Png(Barcodes.IntelligentMail(tracking, routing)));
        Assert.Equal(tracking + routing, result.Text);
        Assert.Equal("]X0", result.SymbologyIdentifier);
    }

    [Fact]
    public void ReadsRandomCodes()
    {
        var random = new Random(9);
        foreach (var routingLength in new[] { 0, 5, 9, 11, 0, 5, 9, 11, 5, 11 })
        {
            var tracking = random.Next(10) + random.Next(5).ToString() + string.Concat(Enumerable.Range(0, 18).Select(_ => (char)('0' + random.Next(10))));
            var routing = string.Concat(Enumerable.Range(0, routingLength).Select(_ => (char)('0' + random.Next(10))));
            Assert.Equal(tracking + routing, ReadImb(ImageHelper.Png(Barcodes.IntelligentMail(tracking, routing))).Text);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int quarterTurns)
    {
        var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.IntelligentMail("01234567094987654321", "01234567891")), quarterTurns);
        Assert.Equal("0123456709498765432101234567891", ReadImb(image).Text);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(-12)]
    [InlineData(200)]
    [InlineData(3)]
    [InlineData(33)]
    [InlineData(-45)]
    [InlineData(75)]
    public void ReadsAtAnAngle(double degrees)
    {
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.IntelligentMail("01234567094987654321", "01234").ModuleSize(3)), degrees);
        Assert.Equal("0123456709498765432101234", ReadImb(image).Text);
    }

    [Fact]
    public void ReadsSmallTurnedSymbols()
    {
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.IntelligentMail("01234567094987654321", "012345678")), 52);
        Assert.Equal("01234567094987654321012345678", ReadImb(image).Text);
    }

    [Fact]
    public void ReadsScaledWithNoiseAndJpeg()
    {
        var noisy = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.IntelligentMail("01234567094987654321", "012345678")), 1.6), 40);
        Assert.Equal("01234567094987654321012345678", ReadImb(noisy).Text);
        var jpeg = BarcodeImage.Decode(Barcodes.IntelligentMail("01234567094987654321").ModuleSize(3).ToJpeg());
        Assert.Equal("01234567094987654321", ReadImb(jpeg).Text);
    }

    [Fact]
    public void ReadsWithDefaultOptions()
    {
        var result = BarcodeReader.Read(Barcodes.IntelligentMail("01234567094987654321", "01234").ToPng());
        Assert.Equal(BarcodeType.IntelligentMail, result!.Type);
    }

    [Fact]
    public void RejectsAWrongBar()
    {
        var m = Barcodes.IntelligentMail("01234567094987654321").Encode();
        var d = Enumerable.Range(0, 65).Select(b => m[2 * b, m.Height - 1]).ToArray();
        var a = Enumerable.Range(0, 65).Select(b => m[2 * b, 0]).ToArray();
        Assert.Equal("01234567094987654321", TerraFluent.Barcode.Reader.Postal.IntelligentMailReader.DecodeBars(d, a));
        d[10] = !d[10];
        Assert.Null(TerraFluent.Barcode.Reader.Postal.IntelligentMailReader.DecodeBars(d, a));
    }
}
