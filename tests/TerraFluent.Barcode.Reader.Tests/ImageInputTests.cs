namespace TerraFluent.Barcode.Reader.Tests;

public class ImageInputTests
{
    private static readonly BarcodeImage Sample = ImageHelper.Png(Barcodes.QrCode("PNG input test").ModuleSize(3));

    [Theory]
    [InlineData(0, 1, false, 0)]
    [InlineData(0, 2, false, 1)]
    [InlineData(0, 4, true, 2)]
    [InlineData(0, 8, false, 3)]
    [InlineData(0, 16, true, 4)]
    [InlineData(2, 8, false, 4)]
    [InlineData(2, 16, false, 2)]
    [InlineData(3, 1, true, 0)]
    [InlineData(3, 8, false, 1)]
    [InlineData(4, 8, true, 3)]
    [InlineData(6, 8, false, 4)]
    [InlineData(6, 16, true, 1)]
    public void ReadsPngVariants(int colourType, int bitDepth, bool interlaced, int filter)
    {
        var png = TestPng.Encode(Sample.Luminance, Sample.Width, Sample.Height, colourType, bitDepth, interlaced, filter);
        var image = BarcodeImage.Decode(png);
        Assert.Equal(Sample.Width, image.Width);
        Assert.Equal(Sample.Height, image.Height);
        Assert.Equal("PNG input test", BarcodeReader.Read(png)?.Text);
    }

    [Theory]
    [InlineData(BarcodePixelFormat.Gray8, 1)]
    [InlineData(BarcodePixelFormat.Rgb24, 3)]
    [InlineData(BarcodePixelFormat.Bgr24, 3)]
    [InlineData(BarcodePixelFormat.Rgba32, 4)]
    [InlineData(BarcodePixelFormat.Bgra32, 4)]
    public void ReadsRawPixelsWithPaddedRows(BarcodePixelFormat format, int bpp)
    {
        int w = Sample.Width, h = Sample.Height, stride = w * bpp + 7;
        var pixels = new byte[stride * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var g = Sample.Luminance[y * w + x];
                for (var c = 0; c < bpp; c++) pixels[y * stride + x * bpp + c] = c == 3 ? (byte)255 : g;
            }
        }

        var image = BarcodeImage.FromPixels(pixels, w, h, format, stride);
        Assert.Equal(Sample.Luminance, image.Luminance);
        Assert.Equal("PNG input test", BarcodeReader.Read(image)?.Text);
    }

    [Fact]
    public void TransparentPixelsAreWhite()
    {
        var image = BarcodeImage.FromPixels(new byte[] { 0, 0, 0, 0, 0, 0, 0, 255 }, 2, 1, BarcodePixelFormat.Rgba32);
        Assert.Equal(new byte[] { 255, 0 }, image.Luminance);
    }

    [Fact]
    public void ReadsFromStreamAndFile()
    {
        var png = Barcodes.Code128("STREAM").ToPng();
        Assert.Equal("STREAM", BarcodeReader.Read(new MemoryStream(png))?.Text);
        Assert.Single(BarcodeReader.ReadAll(new MemoryStream(png)));

        var path = Path.Combine(Path.GetTempPath(), $"tf-reader-{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(path, png);
            Assert.Equal("STREAM", BarcodeReader.ReadFile(path)?.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RejectsOtherFormatsClearly()
    {
        var gif = System.Text.Encoding.ASCII.GetBytes("GIF89a\u0001\u0000\u0001\u0000");
        var ex = Assert.Throws<NotSupportedException>(() => BarcodeReader.Read(gif));
        Assert.Contains("FromPixels", ex.Message);
        Assert.Throws<ArgumentException>(() => BarcodeReader.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
        Assert.Throws<ArgumentNullException>(() => BarcodeReader.Read((byte[])null!));
        Assert.Throws<ArgumentNullException>(() => BarcodeReader.Read((BarcodeImage)null!));
    }

    [Fact]
    public void RejectsTruncatedPng()
    {
        var png = Barcodes.QrCode("truncated").ToPng();
        Assert.Throws<ArgumentException>(() => BarcodeReader.Read(png.Take(png.Length / 2).ToArray()));
    }

    [Fact]
    public void ValidatesPixelBuffers()
    {
        Assert.Throws<ArgumentException>(() => BarcodeImage.FromPixels(new byte[10], 4, 4, BarcodePixelFormat.Gray8));
        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeImage.FromPixels(new byte[16], 0, 4, BarcodePixelFormat.Gray8));
        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeImage.FromPixels(new byte[64], 4, 4, BarcodePixelFormat.Rgb24, stride: 5));
    }

    [Fact]
    public void EnforcesTheImageSizeLimit()
    {
        var png = Barcodes.QrCode("limit").ToPng();
        Assert.Throws<ArgumentException>(() => BarcodeReader.Read(png, new BarcodeReaderOptions { MaxImagePixels = 100 }));
        var image = BarcodeImage.Decode(png);
        Assert.Throws<ArgumentException>(() => BarcodeReader.Read(image, new BarcodeReaderOptions { MaxImagePixels = 100 }));
    }
}
