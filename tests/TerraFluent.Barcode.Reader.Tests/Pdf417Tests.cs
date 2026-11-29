using ZXing;
using ZXing.PDF417;
using ZXing.PDF417.Internal;

namespace TerraFluent.Barcode.Reader.Tests;

public class Pdf417Tests
{
    private static readonly BarcodeReaderOptions Pdf417Only = new() { Formats = new[] { BarcodeType.Pdf417 } };

    private static BarcodeResult ReadPdf417(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? Pdf417Only);
        Assert.True(result is not null, "No PDF417 found.");
        Assert.Equal(BarcodeType.Pdf417, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Hello, PDF417!")]
    [InlineData("Mixed Case text; with Punctuation? {and} more: 123.45 $")]
    [InlineData("1234567890123456789012345678901234567890")]
    [InlineData("Latin-1: café, naïve, £5")]
    [InlineData("UTF-8 via ECI: 日本語 😀")]
    [InlineData("Control\tchars\r\nand\u0001more")]
    public void ReadsGeneratedText(string value)
    {
        var result = ReadPdf417(ImageHelper.Png(Barcodes.Pdf417(value)));
        Assert.Equal(value, result.Text);
        Assert.Equal(0, result.ErrorsCorrected);
        Assert.Equal(value.Any(c => c > 127) ? "]L1" : "]L2", result.SymbologyIdentifier);
    }

    [Fact]
    public void ReadsBinaryBytes()
    {
        var bytes = Enumerable.Range(0, 64).Select(i => (char)(i * 37 % 128)).ToArray();
        var value = new string(bytes);
        var result = ReadPdf417(ImageHelper.Png(Barcodes.Pdf417(value)));
        Assert.Equal(value, result.Text);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    [InlineData(6, 4)]
    [InlineData(12, 5)]
    [InlineData(30, 8)]
    public void ReadsColumnsAndLevels(int columns, int level)
    {
        var value = "PDF417 columns and levels " + columns + "/" + level + " " + new string('x', columns * 3);
        var result = ReadPdf417(ImageHelper.Png(Barcodes.Pdf417(value).Pdf417Columns(columns).Pdf417ErrorCorrection(level)));
        Assert.Equal(value, result.Text);
    }

    [Fact]
    public void ReadsLongData()
    {
        var random = new Random(5);
        var value = new string(Enumerable.Range(0, 900).Select(_ => (char)random.Next(32, 127)).ToArray());
        var result = ReadPdf417(ImageHelper.Png(Barcodes.Pdf417(value).Pdf417ErrorCorrection(2)));
        Assert.Equal(value, result.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int quarterTurns)
    {
        var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.Pdf417("Turned PDF417").ModuleSize(3)), quarterTurns);
        Assert.Equal("Turned PDF417", ReadPdf417(image).Text);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-11)]
    [InlineData(23)]
    [InlineData(45)]
    [InlineData(-67)]
    [InlineData(135)]
    [InlineData(200)]
    public void ReadsAtAnyAngle(double degrees)
    {
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.Pdf417("Rotated PDF417 symbol").ModuleSize(3)), degrees);
        Assert.Equal("Rotated PDF417 symbol", ReadPdf417(image).Text);
    }

    [Fact]
    public void ReadsScaledWithNoise()
    {
        var image = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.Pdf417("Scaled and noisy")), 1.7), 40);
        Assert.Equal("Scaled and noisy", ReadPdf417(image).Text);
    }

    [Fact]
    public void CorrectsDamage()
    {
        var builder = Barcodes.Pdf417("Damaged PDF417 still reads").Pdf417ErrorCorrection(5).ModuleSize(2);
        var image = ImageHelper.Png(builder);
        var pixels = image.Luminance.ToArray();
        // Paint over a block in the middle of the data columns.
        for (var y = image.Height / 3; y < image.Height / 2; y++)
        {
            for (var x = image.Width / 3; x < image.Width / 2; x++) pixels[y * image.Width + x] = 255;
        }

        var damaged = BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8);
        var result = ReadPdf417(damaged);
        Assert.Equal("Damaged PDF417 still reads", result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Fact]
    public void ReportsCornersClockwise()
    {
        var image = Pad(ImageHelper.Png(Barcodes.Pdf417("Corners")), 40, 30);
        var corners = ReadPdf417(image).Corners;
        Assert.Equal(4, corners.Count);
        Assert.True(corners[0].X < corners[1].X && corners[0].Y < corners[3].Y);
        Assert.InRange(corners[0].X, 38, 50);
        Assert.InRange(corners[0].Y, 28, 36);
    }

    private static BarcodeImage Pad(BarcodeImage image, int left, int top) =>
        ImageHelper.Pad(image, left, top, image.Width + 2 * left, image.Height + 2 * top);

    [Theory]
    [InlineData(Compaction.TEXT, "Text compaction from another encoder: Hello World 42!")]
    [InlineData(Compaction.BYTE, "Byte compaction: \u0001\u0002 binary-ish data")]
    [InlineData(Compaction.NUMERIC, "123456789012345678901234567890")]
    [InlineData(Compaction.AUTO, "AUTO mode 12345678901234567890 mixed with text")]
    public void ReadsZxingCompaction(Compaction compaction, string value)
    {
        var image = ZxingImages.Draw(ZXing.BarcodeFormat.PDF_417, value, 600, 0, o =>
        {
            o.Hints[EncodeHintType.PDF417_COMPACTION] = compaction;
            o.Margin = 10;
        });
        Assert.Equal(value, ReadPdf417(image).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadAllFindsSeveralSymbols(bool stacked)
    {
        var a = ImageHelper.Png(Barcodes.Pdf417("First PDF417 symbol").Pdf417Columns(3));
        var b = ImageHelper.Png(Barcodes.Pdf417("Second one, a little longer").Pdf417Columns(4));
        int w = stacked ? Math.Max(a.Width, b.Width) + 40 : a.Width + b.Width + 80, h = stacked ? a.Height + b.Height + 80 : Math.Max(a.Height, b.Height) + 40;
        var pixels = Enumerable.Repeat((byte)255, w * h).ToArray();
        void Blit(BarcodeImage img, int left, int top)
        {
            for (var y = 0; y < img.Height; y++) Buffer.BlockCopy(img.Luminance, y * img.Width, pixels, (y + top) * w + left, img.Width);
        }

        Blit(a, 20, 20);
        if (stacked) Blit(b, 20, a.Height + 60);
        else Blit(b, a.Width + 60, 20);
        var results = BarcodeReader.ReadAll(BarcodeImage.FromPixels(pixels, w, h, BarcodePixelFormat.Gray8), Pdf417Only);
        Assert.Equal(new[] { "First PDF417 symbol", "Second one, a little longer" }, results.Select(r => r.Text).OrderBy(t => t));
    }

    [Fact]
    public void ReadsJpeg()
    {
        var png = Barcodes.Pdf417("JPEG PDF417").ModuleSize(3).ToJpeg();
        Assert.Equal("JPEG PDF417", ReadPdf417(BarcodeImage.Decode(png)).Text);
    }
}
