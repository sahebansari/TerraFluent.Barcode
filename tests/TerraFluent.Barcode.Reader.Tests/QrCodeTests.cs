
namespace TerraFluent.Barcode.Reader.Tests;

public class QrCodeTests
{
    private static readonly BarcodeReaderOptions QrOnly = new() { Formats = new[] { BarcodeType.QrCode } };

    private static BarcodeResult ReadQr(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? QrOnly);
        Assert.True(result is not null, "No QR code found.");
        Assert.Equal(BarcodeType.QrCode, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("Hello, world!")]
    [InlineData("0123456789012345678901234567890")]
    [InlineData("HTTPS://EXAMPLE.COM/ABC-123")]
    [InlineData("https://terrafluent.dev/barcode/?q=reader&lang=en")]
    [InlineData("Ünïcödé text, 日本語, emoji 😀")]
    [InlineData("12345 mixed ABCDEF segments 67890 and bytes!")]
    [InlineData("a")]
    public void ReadsGeneratedText(string value)
    {
        var result = ReadQr(ImageHelper.Png(Barcodes.QrCode(value)));
        Assert.Equal(value, result.Text);
        Assert.Equal(0, result.ErrorsCorrected);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(value), result.Bytes);
        Assert.False(result.IsGs1);
        Assert.Equal(value.Any(c => c > 127) ? "]Q2" : "]Q1", result.SymbologyIdentifier);
    }

    [Theory]
    [InlineData(QrErrorCorrectionLevel.L)]
    [InlineData(QrErrorCorrectionLevel.M)]
    [InlineData(QrErrorCorrectionLevel.Q)]
    [InlineData(QrErrorCorrectionLevel.H)]
    public void ReadsEveryVersion(QrErrorCorrectionLevel level)
    {
        // Lengths chosen to walk through the versions; module size 2 keeps version 40 small.
        var versions = new HashSet<int>();
        var random = new Random(7);
        for (var length = 1; length < 3000; length = length * 5 / 4 + 3)
        {
            var value = new string(Enumerable.Range(0, length).Select(_ => (char)random.Next(33, 127)).ToArray());
            BarcodeBuilder builder;
            try
            {
                builder = Barcodes.QrCode(value).ErrorCorrection(level).ModuleSize(2);
                builder.Encode();
            }
            catch (ArgumentException)
            {
                break; // longer than version 40 holds at this level
            }

            var result = ReadQr(ImageHelper.Png(builder));
            Assert.Equal(value, result.Text);
            Assert.Equal(level, result.QrErrorCorrection);
            versions.Add(result.QrVersion!.Value);
        }

        Assert.Contains(1, versions);
        Assert.True(versions.Max() >= 30, $"Highest version read: {versions.Max()}");
        Assert.True(versions.Count >= 18, $"Versions read: {string.Join(",", versions.OrderBy(v => v))}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(9)]
    public void ReadsAnyModuleSize(int moduleSize)
    {
        var result = ReadQr(ImageHelper.Png(Barcodes.QrCode("Module size test 0123456789").ModuleSize(moduleSize)));
        Assert.Equal("Module size test 0123456789", result.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int turns)
    {
        const string value = "Rotated QR code, version 3 or so: 0123456789";
        var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.QrCode(value)), turns);
        Assert.Equal(value, ReadQr(image).Text);
    }

    [Fact]
    public void ReadsMirrored()
    {
        const string value = "Mirror image";
        var image = ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.QrCode(value)));
        Assert.Equal(value, ReadQr(image).Text);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(22.5)]
    [InlineData(45)]
    [InlineData(63)]
    [InlineData(-30)]
    [InlineData(150)]
    public void ReadsAnyAngle(double degrees)
    {
        const string value = "https://terrafluent.dev/barcode/reader";
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.QrCode(value).ModuleSize(5)), degrees);
        Assert.Equal(value, ReadQr(image).Text);
    }

    [Fact]
    public void ReadsLargeVersionAtAnAngle()
    {
        var value = string.Concat(Enumerable.Repeat("Version ten plus, rotated. ", 12));
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.QrCode(value).ModuleSize(4)), 17);
        var result = ReadQr(image);
        Assert.Equal(value, result.Text);
        Assert.True(result.QrVersion >= 10);
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(2.3)]
    [InlineData(0.8)]
    public void ReadsResampledImages(double factor)
    {
        const string value = "Scaled with blurred edges";
        var image = ImageHelper.Scale(ImageHelper.Png(Barcodes.QrCode(value).ModuleSize(4)), factor);
        Assert.Equal(value, ReadQr(image).Text);
    }

    [Fact]
    public void ReportsCornersAndVersion()
    {
        // Module size 4, quiet zone 4: version 1 (21 modules) spans pixels 16 to 100.
        var result = ReadQr(ImageHelper.Png(Barcodes.QrCode("Corners").ModuleSize(4)));
        Assert.Equal(1, result.QrVersion);
        Assert.Equal(4, result.Corners.Count);
        var expected = new[] { (16f, 16f), (100f, 16f), (100f, 100f), (16f, 100f) };
        for (var i = 0; i < 4; i++)
        {
            Assert.InRange(result.Corners[i].X, expected[i].Item1 - 1.5f, expected[i].Item1 + 1.5f);
            Assert.InRange(result.Corners[i].Y, expected[i].Item2 - 1.5f, expected[i].Item2 + 1.5f);
        }
    }

    [Fact]
    public void CornersFollowTheSymbolWhenUpsideDown()
    {
        var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.QrCode("Upside down").ModuleSize(4)), 2);
        var result = ReadQr(image);
        // The symbol's top-left corner is now at the bottom-right of the image.
        Assert.True(result.Corners[0].X > image.Width / 2 && result.Corners[0].Y > image.Height / 2);
    }

    [Theory]
    [InlineData(QrErrorCorrectionLevel.L, 0.04)]
    [InlineData(QrErrorCorrectionLevel.M, 0.08)]
    [InlineData(QrErrorCorrectionLevel.H, 0.18)]
    public void CorrectsDamage(QrErrorCorrectionLevel level, double fraction)
    {
        const string value = "Error correction repairs damaged modules; this text is long enough to span blocks.";
        var builder = Barcodes.QrCode(value).ErrorCorrection(level).ModuleSize(4);
        var size = builder.Encode().Width;
        var image = ImageHelper.Png(builder);

        // Scribble over a horizontal band of the data area, away from the finder patterns.
        var pixels = (byte[])image.Luminance.Clone();
        var bandHeight = Math.Max(1, (int)(size * fraction));
        var random = new Random(3);
        var top = (4 + size / 2) * 4;
        for (var my = 0; my < bandHeight; my++)
        {
            for (var mx = 9; mx < size - 9; mx++)
            {
                var v = (byte)(random.Next(2) * 255);
                for (var py = 0; py < 4; py++)
                {
                    for (var px = 0; px < 4; px++) pixels[(top + my * 4 + py) * image.Width + (4 + mx) * 4 + px] = v;
                }
            }
        }

        var result = ReadQr(BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8));
        Assert.Equal(value, result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Theory]
    [InlineData(QrModuleStyle.Rounded, QrEyeStyle.Rounded)]
    [InlineData(QrModuleStyle.Dots, QrEyeStyle.Circle)]
    [InlineData(QrModuleStyle.Connected, QrEyeStyle.Square)]
    public void ReadsStyledCodes(QrModuleStyle modules, QrEyeStyle eyes)
    {
        const string value = "Styled QR code";
        var builder = Barcodes.QrCode(value).ModuleSize(8).ModuleStyle(modules).EyeStyle(eyes).ErrorCorrection(QrErrorCorrectionLevel.Q);
        Assert.Equal(value, ReadQr(ImageHelper.Png(builder)).Text);
    }

    [Fact]
    public void ReadsColouredAndGradientCodes()
    {
        const string value = "Colours";
        var builder = Barcodes.QrCode(value).ModuleSize(6).Gradient("#1E3A8A", "#7C3AED").EyeColor("#B91C1C").Background("#FFFBEB");
        Assert.Equal(value, ReadQr(ImageHelper.Png(builder)).Text);
    }

    [Fact]
    public void ReadsTransparentBackground()
    {
        const string value = "Transparent";
        Assert.Equal(value, ReadQr(ImageHelper.Png(Barcodes.QrCode(value).TransparentBackground())).Text);
    }

    [Fact]
    public void InvertedCodesNeedTryInverted()
    {
        const string value = "Light on dark";
        var image = ImageHelper.Png(Barcodes.QrCode(value).Foreground("#FFFFFF").Background("#000000"));
        Assert.Null(BarcodeReader.Read(image, QrOnly));
        var result = BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = QrOnly.Formats, TryInverted = true });
        Assert.Equal(value, result?.Text);
    }

    [Fact]
    public void ReadsCodeOnALargeCanvas()
    {
        const string value = "Small code, big photo";
        var code = ImageHelper.Png(Barcodes.QrCode(value).ModuleSize(3));
        var image = ImageHelper.Pad(code, 700, 420, 1600, 1200, 230);
        Assert.Equal(value, ReadQr(image).Text);
    }

    [Fact]
    public void ReadsNoisyUnevenlyLitImagesWhenTryingHarder()
    {
        const string value = "Shadows and noise";
        var image = ImageHelper.Noise(ImageHelper.Lighting(ImageHelper.Png(Barcodes.QrCode(value).ModuleSize(6)), 40, 200, 140), 25);
        var result = BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = QrOnly.Formats, TryHarder = true });
        Assert.Equal(value, result?.Text);
    }

    [Fact]
    public void ReadAllFindsSeveralCodes()
    {
        var a = ImageHelper.Png(Barcodes.QrCode("First code").ModuleSize(4));
        var b = ImageHelper.Png(Barcodes.QrCode("Second code, a bit longer to change the version").ModuleSize(4));
        var canvas = Enumerable.Repeat((byte)255, 700 * 300).ToArray();
        for (var y = 0; y < a.Height; y++) Buffer.BlockCopy(a.Luminance, y * a.Width, canvas, (y + 20) * 700 + 20, a.Width);
        for (var y = 0; y < b.Height; y++) Buffer.BlockCopy(b.Luminance, y * b.Width, canvas, (y + 20) * 700 + 300, b.Width);
        var image = BarcodeImage.FromPixels(canvas, 700, 300, BarcodePixelFormat.Gray8);

        var texts = BarcodeReader.ReadAll(image, QrOnly).Select(r => r.Text).OrderBy(t => t, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "First code", "Second code, a bit longer to change the version" }, texts);
    }

    [Fact]
    public void BinaryContentIsInBytes()
    {
        // ZXing writes byte mode in ISO-8859-1 without an ECI; the bytes come back unchanged.
        var payload = new byte[] { 0x00, 0xFF, 0x80, 0x10, 0xC3, 0x28, 0x7F };
        var text = new string(payload.Select(b => (char)b).ToArray());
        var result = ReadQr(ZxingImages.QrCode(text, "ISO-8859-1"));
        Assert.Equal(payload, result.Bytes);
        Assert.Equal(text, result.Text);
    }
}
