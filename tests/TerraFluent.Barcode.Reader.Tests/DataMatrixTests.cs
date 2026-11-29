using ZXing;
using ZXing.Datamatrix;
using ZXing.Datamatrix.Encoder;

namespace TerraFluent.Barcode.Reader.Tests;

public class DataMatrixTests
{
    private static readonly BarcodeReaderOptions DmOnly = new() { Formats = new[] { BarcodeType.DataMatrix } };

    private static BarcodeResult ReadDm(BarcodeImage image, BarcodeReaderOptions? options = null)
    {
        var result = BarcodeReader.Read(image, options ?? DmOnly);
        Assert.True(result is not null, "No Data Matrix found.");
        Assert.Equal(BarcodeType.DataMatrix, result!.Type);
        return result;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Hello, Data Matrix!")]
    [InlineData("0123456789012345678901234567890123456789")]
    [InlineData("Latin-1: café, naïve, £5")]
    [InlineData("UTF-8 via ECI: 日本語 😀")]
    [InlineData("Control\tchars\r\nand\u0001more")]
    public void ReadsGeneratedText(string value)
    {
        var result = ReadDm(ImageHelper.Png(Barcodes.DataMatrix(value)));
        Assert.Equal(value, result.Text);
        Assert.Equal(0, result.ErrorsCorrected);
    }

    [Fact]
    public void ReadsEverySymbolSize()
    {
        var sizes = new HashSet<string>();
        var random = new Random(9);
        foreach (var shape in new[] { DataMatrixShape.Square, DataMatrixShape.Rectangle })
        {
            for (var length = 1; length < 1600; length = length * 6 / 5 + 1)
            {
                var value = new string(Enumerable.Range(0, length).Select(_ => (char)random.Next(65, 91)).ToArray());
                BarcodeBuilder builder;
                try
                {
                    builder = Barcodes.DataMatrix(value).DataMatrixShape(shape).ModuleSize(2);
                    builder.Encode();
                }
                catch (ArgumentException)
                {
                    break;
                }

                var m = builder.Encode();
                var result = ReadDm(ImageHelper.Png(builder));
                Assert.Equal(value, result.Text);
                sizes.Add($"{m.Height}x{m.Width}");
            }
        }

        Assert.Contains("144x144", sizes);
        Assert.Contains("16x48", sizes);
        Assert.True(sizes.Count >= 20, string.Join(", ", sizes));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReadsQuarterTurns(int turns)
    {
        const string value = "Rotated Data Matrix";
        Assert.Equal(value, ReadDm(ImageHelper.Rotate90(ImageHelper.Png(Barcodes.DataMatrix(value)), turns)).Text);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(33)]
    [InlineData(45)]
    [InlineData(-71)]
    [InlineData(200)]
    public void ReadsAnyAngle(double degrees)
    {
        const string value = "https://terrafluent.dev/barcode/datamatrix";
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.DataMatrix(value).ModuleSize(6)), degrees);
        Assert.Equal(value, ReadDm(image).Text);
    }

    [Fact]
    public void ReadsRectangularAtAnAngle()
    {
        const string value = "Rectangular 1234567890";
        var image = ImageHelper.Rotate(ImageHelper.Png(Barcodes.DataMatrix(value).DataMatrixShape(DataMatrixShape.Rectangle).ModuleSize(5)), 25);
        Assert.Equal(value, ReadDm(image).Text);
    }

    [Fact]
    public void ReadsMirrored()
    {
        Assert.Equal("Mirror", ReadDm(ImageHelper.MirrorHorizontally(ImageHelper.Png(Barcodes.DataMatrix("Mirror")))).Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.6)]
    [InlineData(3.3)]
    public void ReadsScaledImages(double factor)
    {
        const string value = "Scaled Data Matrix 42";
        var image = ImageHelper.Scale(ImageHelper.Png(Barcodes.DataMatrix(value).ModuleSize(3)), factor);
        Assert.Equal(value, ReadDm(image).Text);
    }

    [Fact]
    public void CorrectsDamage()
    {
        const string value = "Data Matrix error correction test, long enough for a 26x26 symbol or so";
        var builder = Barcodes.DataMatrix(value).ModuleSize(4);
        var size = builder.Encode().Width;
        var image = ImageHelper.Png(builder);
        var pixels = (byte[])image.Luminance.Clone();
        var quiet = 2 * 4;

        // Paint a solid block over the middle of the data area.
        for (var y = quiet + size * 4 * 2 / 5; y < quiet + size * 4 * 3 / 5; y++)
        {
            for (var x = quiet + size * 4 * 2 / 5; x < quiet + size * 4 * 3 / 5; x++) pixels[y * image.Width + x] = 0;
        }

        var result = ReadDm(BarcodeImage.FromPixels(pixels, image.Width, image.Height, BarcodePixelFormat.Gray8));
        Assert.Equal(value, result.Text);
        Assert.True(result.ErrorsCorrected > 0);
    }

    [Fact]
    public void ReadsFromJpeg()
    {
        Assert.Equal("JPEG Data Matrix", BarcodeReader.Read(Barcodes.DataMatrix("JPEG Data Matrix").ModuleSize(4).JpegQuality(50).ToJpeg())?.Text);
    }

    [Fact]
    public void ReadAllFindsSeveralSymbols()
    {
        var a = ImageHelper.Png(Barcodes.DataMatrix("first").ModuleSize(4));
        var b = ImageHelper.Png(Barcodes.DataMatrix("second symbol").ModuleSize(4));
        var width = a.Width + b.Width + 60;
        var height = Math.Max(a.Height, b.Height) + 40;
        var canvas = Enumerable.Repeat((byte)255, width * height).ToArray();
        for (var y = 0; y < a.Height; y++) Buffer.BlockCopy(a.Luminance, y * a.Width, canvas, (y + 20) * width + 20, a.Width);
        for (var y = 0; y < b.Height; y++) Buffer.BlockCopy(b.Luminance, y * b.Width, canvas, (y + 20) * width + 40 + a.Width, b.Width);
        var texts = BarcodeReader.ReadAll(BarcodeImage.FromPixels(canvas, width, height, BarcodePixelFormat.Gray8), DmOnly).Select(r => r.Text).OrderBy(t => t, StringComparer.Ordinal);
        Assert.Equal(new[] { "first", "second symbol" }, texts);
    }

    public static TheoryData<int, string> ZxingEncodations => new()
    {
        { (int)Encodation.ASCII, "ASCII encodation 0123456789" },
        { (int)Encodation.C40, "C40 ENCODATION ABCDEFGHIJ 0123 MIXED lower" },
        { (int)Encodation.TEXT, "text encodation abcdefghij UPPER 0123" },
        { (int)Encodation.X12, "X12*ENCODATION>0123456789 ABC\r" },
        { (int)Encodation.EDIFACT, "EDIFACT ENCODATION: @ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_ !?" },
        { (int)Encodation.BASE256, "Base256 ÿé binary-ish bytes" },
    };

    [Theory]
    [MemberData(nameof(ZxingEncodations))]
    public void ReadsZxingEncodations(int encodation, string value)
    {
        var image = ZxingImages.Draw(BarcodeFormat.DATA_MATRIX, value, 0, 0, o =>
        {
            var dm = new DatamatrixEncodingOptions { DefaultEncodation = encodation };
            o.Hints[EncodeHintType.DATA_MATRIX_DEFAULT_ENCODATION] = encodation;
            o.Margin = 4;
        });
        Assert.Equal(value, ReadDm(Scale(image)).Text);
    }

    private static DataMatrix.DataMatrixBitstreamParser.Parsed Parse(params int[] codewords) =>
        DataMatrix.DataMatrixBitstreamParser.Parse(codewords.Select(c => (byte)c).ToArray())!;

    [Fact]
    public void ParsesGs1Fnc1()
    {
        // FNC1, "01" "09" "50" "11" "01" "53" "00" "03", "10" "AB", FNC1 as separator, "17" "25" "01" "01"
        var parsed = Parse(232, 131, 139, 180, 141, 131, 183, 130, 133, 140, 'A' + 1, 'B' + 1, 232, 147, 155, 131, 131);
        Assert.True(parsed.IsGs1);
        Assert.Equal("]d2", parsed.SymbologyIdentifier);
        Assert.Equal("01095011015300031" + "0AB\u001D17250101", parsed.Text);
    }

    [Fact]
    public void ParsesMacro05AndPadding()
    {
        var parsed = Parse(236, 'H' + 1, 'I' + 1, 129, 175, 70);
        Assert.Equal("[)>\u001E05\u001DHI\u001E\u0004", parsed.Text);
    }

    [Fact]
    public void ParsesUpperShiftAndEci()
    {
        Assert.Equal("é", Parse(235, 0xE9 - 128 + 1).Text);
        var parsed = Parse(241, 27, 'A' + 1);
        Assert.Equal("]d4", parsed.SymbologyIdentifier);
        Assert.Equal("A", parsed.Text);
    }

    [Fact]
    public void ParsesC40ShiftsAcrossCodewordPairs()
    {
        // C40 latch, then values: shift 2 (1), '!' (0), 'A' (14) | shift 3 (2), 'b' (2), unlatch.
        static int[] Pair(int a, int b, int c) { var v = 1600 * a + 40 * b + c + 1; return new[] { v / 256, v % 256 }; }
        var data = new[] { 230 }.Concat(Pair(1, 0, 14)).Concat(Pair(2, 2, 3)).Concat(new[] { 254, 'Z' + 1 }).ToArray();
        Assert.Equal("!Ab Z", Parse(data).Text);
    }

    [Fact]
    public void ParsesBase256()
    {
        // Base 256 latch at position 1; length 3 and bytes 0x00 0xFF 0x41, each randomised by position.
        static int Randomise(int value, int position) => (value + 149 * position % 255 + 1) % 256;
        var parsed = Parse(231, Randomise(3, 2), Randomise(0x00, 3), Randomise(0xFF, 4), Randomise(0x41, 5));
        Assert.Equal(new byte[] { 0x00, 0xFF, 0x41 }, parsed.Bytes);
    }

    /// <summary>ZXing draws one pixel per module; scale up so the test is not only about 1-pixel modules.</summary>
    private static BarcodeImage Scale(BarcodeImage image) => ImageHelper.Scale(image, 4);
}
