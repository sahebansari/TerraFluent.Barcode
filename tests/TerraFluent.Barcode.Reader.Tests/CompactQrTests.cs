namespace TerraFluent.Barcode.Reader.Tests;

public class CompactQrTests
{
    private static readonly BarcodeReaderOptions MicroOnly = new() { Formats = new[] { BarcodeType.MicroQrCode } };
    private static readonly BarcodeReaderOptions RmqrOnly = new() { Formats = new[] { BarcodeType.RectangularMicroQrCode } };

    private static BarcodeResult ReadAs(BarcodeType type, BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? (type == BarcodeType.MicroQrCode ? MicroOnly : RmqrOnly));
        Assert.True(result is not null, $"No {type} found.");
        Assert.Equal(type, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("1", QrErrorCorrectionLevel.L, 1)]
    [InlineData("12345", QrErrorCorrectionLevel.L, 1)]
    [InlineData("AB12", QrErrorCorrectionLevel.L, 2)]
    [InlineData("123456", QrErrorCorrectionLevel.M, 2)]
    [InlineData("hello", QrErrorCorrectionLevel.L, 3)]
    [InlineData("MICRO QR", QrErrorCorrectionLevel.M, 3)]
    [InlineData("Micro QR, M4", QrErrorCorrectionLevel.L, 4)]
    [InlineData("café 12345", QrErrorCorrectionLevel.M, 4)]
    [InlineData("Q LEVEL", QrErrorCorrectionLevel.Q, 4)]
    public void ReadsMicroQrVersions(string value, QrErrorCorrectionLevel level, int version)
    {
        var builder = Barcodes.MicroQrCode(value).ErrorCorrection(level).ModuleSize(4);
        Assert.Equal(version * 2 + 9, builder.Encode().Width);
        var result = ReadAs(BarcodeType.MicroQrCode, ImageHelper.Png(builder));
        Assert.Equal(value, result.Text);
        Assert.Equal(version, result.QrVersion);
        Assert.Equal(level, result.QrErrorCorrection);
        Assert.Equal("]Q1", result.SymbologyIdentifier);
    }

    [Fact]
    public void ReadsEveryRmqrSize()
    {
        var sizes = new HashSet<(int, int)>();
        foreach (var height in new[] { 7, 9, 11, 13, 15, 17 })
        {
            foreach (var level in new[] { QrErrorCorrectionLevel.M, QrErrorCorrectionLevel.H })
            {
                for (var length = 1; length < 400; length = length * 3 / 2 + 1)
                {
                    var value = string.Concat(Enumerable.Range(0, length).Select(i => "Rmqr 0123456789 abc"[i % 19]));
                    var builder = Barcodes.RectangularMicroQrCode(value).RectangularMicroQrHeight(height).ErrorCorrection(level).ModuleSize(3);
                    BarcodeMatrix m;
                    try
                    {
                        m = builder.Encode();
                    }
                    catch (ArgumentException)
                    {
                        break;
                    }

                    sizes.Add((m.Width, m.Height));
                    var result = ReadAs(BarcodeType.RectangularMicroQrCode, ImageHelper.Png(builder));
                    Assert.Equal(value, result.Text);
                    Assert.Equal(level, result.QrErrorCorrection);
                }
            }
        }

        Assert.True(sizes.Count >= 30, $"Only {sizes.Count} sizes covered.");
    }

    [Theory]
    [InlineData("Rectangular Micro QR")]
    [InlineData("12345678901234567890")]
    [InlineData("UTF-8: 日本 €")]
    public void ReadsRmqrText(string value)
    {
        var result = ReadAs(BarcodeType.RectangularMicroQrCode, ImageHelper.Png(Barcodes.RectangularMicroQrCode(value).ModuleSize(3)));
        Assert.Equal(value, result.Text);
        Assert.Equal(value.Any(c => c > 127) ? "]Q2" : "]Q1", result.SymbologyIdentifier);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int quarterTurns)
    {
        var micro = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.MicroQrCode("TURNED 42").ModuleSize(4)), quarterTurns);
        Assert.Equal("TURNED 42", ReadAs(BarcodeType.MicroQrCode, micro).Text);
        var rmqr = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.RectangularMicroQrCode("Turned rMQR symbol").ModuleSize(3)), quarterTurns);
        Assert.Equal("Turned rMQR symbol", ReadAs(BarcodeType.RectangularMicroQrCode, rmqr).Text);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(-25)]
    [InlineData(45)]
    [InlineData(160)]
    public void ReadsAtAnyAngle(double degrees)
    {
        var micro = ImageHelper.Rotate(ImageHelper.Png(Barcodes.MicroQrCode("Angle 123").ModuleSize(5)), degrees);
        Assert.Equal("Angle 123", ReadAs(BarcodeType.MicroQrCode, micro).Text);
        var value = "A long rMQR symbol read at an angle";
        var rmqr = ImageHelper.Rotate(ImageHelper.Png(Barcodes.RectangularMicroQrCode(value).RectangularMicroQrHeight(9).ModuleSize(4)), degrees);
        Assert.Equal(value, ReadAs(BarcodeType.RectangularMicroQrCode, rmqr).Text);
    }

    [Fact]
    public void ReadsSmallModulesTurned()
    {
        var micro = ImageHelper.Rotate(ImageHelper.Png(Barcodes.MicroQrCode("SMALL 99").ModuleSize(2)), 21);
        Assert.Equal("SMALL 99", ReadAs(BarcodeType.MicroQrCode, micro).Text);
        var value = "Widest rMQR, small modules";
        var rmqr = ImageHelper.Rotate(ImageHelper.Png(Barcodes.RectangularMicroQrCode(value).RectangularMicroQrHeight(7).ModuleSize(2)), 11);
        Assert.Equal(value, ReadAs(BarcodeType.RectangularMicroQrCode, rmqr).Text);
    }

    [Fact]
    public void ReadsMirrored()
    {
        var micro = ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.MicroQrCode("MIRROR").ModuleSize(4)));
        Assert.Equal("MIRROR", ReadAs(BarcodeType.MicroQrCode, micro).Text);
        var rmqr = ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.RectangularMicroQrCode("Mirrored rMQR").ModuleSize(3)));
        Assert.Equal("Mirrored rMQR", ReadAs(BarcodeType.RectangularMicroQrCode, rmqr).Text);
    }

    [Fact]
    public void ReadsScaledWithNoise()
    {
        var micro = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.MicroQrCode("NOISY 7").ModuleSize(3)), 1.7), 40);
        Assert.Equal("NOISY 7", ReadAs(BarcodeType.MicroQrCode, micro).Text);
        var rmqr = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.RectangularMicroQrCode("Scaled and noisy rMQR").ModuleSize(3)), 1.4), 40);
        Assert.Equal("Scaled and noisy rMQR", ReadAs(BarcodeType.RectangularMicroQrCode, rmqr).Text);
    }

    [Fact]
    public void ReadsJpeg()
    {
        Assert.Equal("JPEG 1", ReadAs(BarcodeType.MicroQrCode, BarcodeImage.Decode(Barcodes.MicroQrCode("JPEG 1").ModuleSize(5).ToJpeg())).Text);
        Assert.Equal("JPEG rMQR", ReadAs(BarcodeType.RectangularMicroQrCode, BarcodeImage.Decode(Barcodes.RectangularMicroQrCode("JPEG rMQR").ModuleSize(4).ToJpeg())).Text);
    }

    [Fact]
    public void ReadsWithDefaultOptions()
    {
        Assert.Equal(BarcodeType.MicroQrCode, BarcodeReader.Read(Barcodes.MicroQrCode("DEFAULT").ModuleSize(4).ToPng())!.Type);
        Assert.Equal(BarcodeType.RectangularMicroQrCode, BarcodeReader.Read(Barcodes.RectangularMicroQrCode("Default options").ModuleSize(3).ToPng())!.Type);
        var qr = BarcodeReader.Read(Barcodes.QrCode("A plain QR code").ModuleSize(4).ToPng());
        Assert.Equal(BarcodeType.QrCode, qr!.Type);
    }

    [Fact]
    public void CorrectsDamage()
    {
        var builder = Barcodes.RectangularMicroQrCode("Damaged but readable").ErrorCorrection(QrErrorCorrectionLevel.H).RectangularMicroQrHeight(13).ModuleSize(4);
        var image = ImageHelper.Png(builder);
        var pixels = image.Luminance.ToArray();
        // Blank a few data modules in the middle of the symbol.
        for (var y = image.Height / 2 - 6; y < image.Height / 2 + 2; y++)
        {
            for (var x = image.Width / 2 - 10; x < image.Width / 2 + 6; x++) pixels[y * image.Width + x] = 255;
        }

        var result = ReadAs(BarcodeType.RectangularMicroQrCode, BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8));
        Assert.Equal("Damaged but readable", result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Fact]
    public void ReadAllFindsSeveralSymbols()
    {
        var a = ImageHelper.Png(Barcodes.MicroQrCode("FIRST").ModuleSize(4));
        var b = ImageHelper.Png(Barcodes.RectangularMicroQrCode("Second symbol").ModuleSize(3));
        var width = a.Width + b.Width + 20;
        var height = Math.Max(a.Height, b.Height) + 20;
        var pixels = Enumerable.Repeat((byte)255, width * height).ToArray();
        void Paste(BarcodeImage img, int left, int top)
        {
            for (var y = 0; y < img.Height; y++)
            {
                for (var x = 0; x < img.Width; x++) pixels[(top + y) * width + left + x] = img.Luminance[y * img.Width + x];
            }
        }

        Paste(a, 5, 5);
        Paste(b, a.Width + 15, 10);
        var results = BarcodeReader.ReadAll(BarcodeImage.FromPixels(pixels, width, height, BarcodePixelFormat.Gray8));
        Assert.Contains(results, r => r.Type == BarcodeType.MicroQrCode && r.Text == "FIRST");
        Assert.Contains(results, r => r.Type == BarcodeType.RectangularMicroQrCode && r.Text == "Second symbol");
    }

    [Fact]
    public void ReportsCorners()
    {
        var corners = ReadAs(BarcodeType.RectangularMicroQrCode, ImageHelper.Png(Barcodes.RectangularMicroQrCode("Corners").RectangularMicroQrHeight(7).ModuleSize(4))).Corners;
        Assert.Equal(4, corners.Count);
        Assert.True(corners[1].X - corners[0].X > 3 * (corners[3].Y - corners[0].Y), "The symbol should be wide: " + string.Join(" ", corners));
    }
}
