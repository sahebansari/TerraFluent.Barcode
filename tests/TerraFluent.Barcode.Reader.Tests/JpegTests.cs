namespace TerraFluent.Barcode.Reader.Tests;

public class JpegTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static TheoryData<string> Variants => new() { "base444", "base420", "prog420", "prog444", "gray-prog", "gray", "restart", "cmyk" };

    [Theory]
    [MemberData(nameof(Variants))]
    public void DecodesJpegVariantsCloseToTheOriginal(string variant)
    {
        foreach (var name in new[] { "qr", "code128" })
        {
            var original = BarcodeImage.Load(Fixture(name + ".png"));
            var jpeg = BarcodeImage.Load(Fixture($"{name}-{variant}.jpg"));
            Assert.Equal(original.Width, jpeg.Width);
            Assert.Equal(original.Height, jpeg.Height);

            double error = 0;
            for (var i = 0; i < original.Luminance.Length; i++) error += Math.Abs(original.Luminance[i] - jpeg.Luminance[i]);
            error /= original.Luminance.Length;
            Assert.True(error < 6, $"{name}-{variant}: mean error {error:0.00} grey levels");
        }
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void ReadsCodesFromJpegVariants(string variant)
    {
        Assert.Equal("https://github.com/sahebansari/TerraFluent.Barcode", BarcodeReader.ReadFile(Fixture($"qr-{variant}.jpg"))?.Text);
        Assert.Equal("TerraFluent-2026", BarcodeReader.ReadFile(Fixture($"code128-{variant}.jpg"))?.Text);
    }

    [Theory]
    [InlineData(BarcodeType.QrCode, "JPEG from TerraFluent.Barcode")]
    [InlineData(BarcodeType.Ean13, "4006381333931")]
    [InlineData(BarcodeType.Code39, "JPEG-39")]
    public void ReadsJpegsFromTheLibrary(BarcodeType type, string value)
    {
        Assert.Equal(value, BarcodeReader.Read(Barcodes.Create(type, value).ToJpeg())?.Text);
        Assert.Equal(value, BarcodeReader.Read(Barcodes.Create(type, value).Foreground("#1A3C8F").JpegQuality(40).ToJpeg())?.Text);
    }

    [Fact]
    public void RejectsTruncatedJpeg()
    {
        var jpeg = File.ReadAllBytes(Fixture("qr-base420.jpg"));
        var cut = jpeg.Take(300).ToArray();
        var ex = Record.Exception(() => BarcodeImage.Decode(cut));
        Assert.True(ex is null || ex is ArgumentException, $"Unexpected {ex?.GetType().Name}");
        Assert.Throws<ArgumentException>(() => BarcodeImage.Decode(jpeg.Take(20).ToArray()));
    }
}
