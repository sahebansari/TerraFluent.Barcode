using ZXing;

namespace TerraFluent.Barcode.Reader.Tests;

public class AztecTests
{
    private static readonly BarcodeReaderOptions AztecOnly = new() { Formats = new[] { BarcodeType.Aztec } };

    private static BarcodeResult ReadAztec(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? AztecOnly);
        Assert.True(result is not null, "No Aztec code found.");
        Assert.Equal(BarcodeType.Aztec, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Hello, Aztec!")]
    [InlineData("mixed Case, digits 0123456789. and punctuation: {}[]")]
    [InlineData("Latin-1: café, naïve, £5")]
    [InlineData("UTF-8 via ECI: 日本語 😀")]
    [InlineData("Control\tchars\r\nand\u0001more\u007f")]
    public void ReadsGeneratedText(string value)
    {
        var result = ReadAztec(ImageHelper.Png(Barcodes.Aztec(value)));
        Assert.Equal(value, result.Text);
        Assert.Equal(0, result.ErrorsCorrected);
        Assert.Equal(value.Any(c => c > 255) ? "]z3" : "]z0", result.SymbologyIdentifier);
    }

    [Fact]
    public void ReadsEveryLayerCount()
    {
        var random = new Random(3);
        var sizes = new HashSet<int>();
        for (var length = 1; length < 3000; length = length * 5 / 4 + 1)
        {
            var value = new string(Enumerable.Range(0, length).Select(_ => (char)random.Next(32, 127)).ToArray());
            var builder = Barcodes.Aztec(value).ModuleSize(2);
            BarcodeMatrix m;
            try
            {
                m = builder.Encode();
            }
            catch (ArgumentException)
            {
                break;
            }

            sizes.Add(m.Width);
            Assert.Equal(value, ReadAztec(ImageHelper.Png(builder)).Text);
        }

        Assert.True(sizes.Count > 15, $"Only {sizes.Count} sizes covered.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int quarterTurns)
    {
        foreach (var value in new[] { "Compact", new string('F', 300) })
        {
            var image = ImageHelper.Rotate90(ImageHelper.Png(Barcodes.Aztec(value).ModuleSize(3)), quarterTurns);
            Assert.Equal(value, ReadAztec(image).Text);
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(-30)]
    [InlineData(45)]
    [InlineData(100)]
    [InlineData(200)]
    public void ReadsAtAnyAngle(double degrees)
    {
        foreach (var value in new[] { "Rotated Aztec", new string('R', 400) })
        {
            var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.Aztec(value).ModuleSize(4)), degrees);
            Assert.Equal(value, ReadAztec(image).Text);
        }
    }

    [Fact]
    public void ReadsLargestSymbolsTurned()
    {
        var random = new Random(8);
        var value = new string(Enumerable.Range(0, 1500).Select(_ => (char)random.Next(32, 127)).ToArray());
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.Aztec(value).ModuleSize(3)), 13);
        Assert.Equal(value, ReadAztec(image).Text);
    }

    [Fact]
    public void ReadsMirrored()
    {
        var image = ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.Aztec("Mirrored Aztec").ModuleSize(3)));
        Assert.Equal("Mirrored Aztec", ReadAztec(image).Text);
    }

    [Fact]
    public void ReadsScaledWithNoise()
    {
        var image = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.Aztec("Scaled and noisy Aztec").ModuleSize(3)), 1.6), 40);
        Assert.Equal("Scaled and noisy Aztec", ReadAztec(image).Text);
    }

    [Fact]
    public void CorrectsDamage()
    {
        var value = "Damaged Aztec still reads";
        var image = ImageHelper.Png(Barcodes.Aztec(value).AztecErrorCorrection(50).ModuleSize(3));
        var pixels = image.Luminance.ToArray();
        for (var y = 0; y < image.Height / 6; y++)
        {
            for (var x = 0; x < image.Width; x++) pixels[y * image.Width + x] = 255;
        }

        var result = ReadAztec(BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8));
        Assert.Equal(value, result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Fact]
    public void ReadsJpeg()
    {
        var jpeg = Barcodes.Aztec("JPEG Aztec").ModuleSize(4).ToJpeg();
        Assert.Equal("JPEG Aztec", ReadAztec(BarcodeImage.Decode(jpeg)).Text);
    }

    [Fact]
    public void ReportsCorners()
    {
        var image = ImageHelper.Png(Barcodes.Aztec("Corners").ModuleSize(4));
        var corners = ReadAztec(image).Corners;
        Assert.Equal(4, corners.Count);
        Assert.True(corners[0].X < corners[1].X && corners[0].Y < corners[3].Y);
    }

    [Theory]
    [InlineData("ZXing Aztec text", 0)]
    [InlineData("Lots of digits 12345678901234567890 and lower case", 0)]
    [InlineData("Bigger ZXing symbol with more layers so that it is full range and has a reference grid around the bullseye", 32)]
    public void ReadsZxingSymbols(string value, int layers)
    {
        var image = ZxingImages.Draw(ZXing.BarcodeFormat.AZTEC, value, layers > 0 ? 700 : 300, layers > 0 ? 700 : 300, o =>
        {
            o.Margin = 4;
            if (layers != 0) o.Hints[EncodeHintType.AZTEC_LAYERS] = layers;
        });
        Assert.Equal(value, ReadAztec(image).Text);
    }

    [Fact]
    public void ParsesFnc1AsGs1()
    {
        // P/S FLG(0) in Upper mode, then digits "01" via D/L.
        var bits = new List<bool>();
        void Add(int v, int n) { for (var i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0); }
        Add(0, 5); Add(0, 5); Add(0, 3); // P/S, FLG(0) = FNC1
        Add(30, 5); Add(2, 4); Add(3, 4); // D/L, "0", "1"
        var parsed = TerraFluent.Barcode.Reader.Aztec.AztecBitstreamParser.Parse(bits.ToArray());
        Assert.NotNull(parsed);
        Assert.True(parsed!.IsGs1);
        Assert.Equal("01", parsed.Text);
        Assert.Equal("]z1", parsed.SymbologyIdentifier);
    }
}
