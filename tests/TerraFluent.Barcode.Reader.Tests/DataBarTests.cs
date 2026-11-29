using TerraFluent.Barcode.Reader.Linear;

namespace TerraFluent.Barcode.Reader.Tests;

public class DataBarTests
{
    private static BarcodeResult ReadAs(BarcodeType type, BarcodeImage image)
    {
        var result = BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = new[] { type } });
        Assert.True(result is not null, $"No {type} found.");
        Assert.Equal(type, result!.Type);
        Assert.True(result.IsGs1);
        Assert.Equal("]e0", result.SymbologyIdentifier);
        return result;
    }

    [Theory]
    [InlineData("0950110153000")]
    [InlineData("00000000000000")]
    [InlineData("9999999999999")]
    [InlineData("20012345678909")]
    [InlineData("1061414100734")]
    public void ReadsOmnidirectional(string gtin)
    {
        var builder = Barcodes.Gs1DataBar(gtin).ModuleSize(2);
        var expected = gtin.Length == 13 ? gtin + CheckDigit(gtin) : gtin;
        var result = ReadAs(BarcodeType.Gs1DataBar, ImageHelper.Png(builder));
        Assert.Equal("01" + expected, result.Text);
        Assert.Equal("(01)" + expected, result.Gs1Text);
    }

    [Fact]
    public void ReadsManyOmnidirectionalValues()
    {
        var random = new Random(5);
        for (var i = 0; i < 40; i++)
        {
            var gtin = string.Concat(Enumerable.Range(0, 13).Select(_ => (char)('0' + random.Next(10))));
            var result = ReadAs(BarcodeType.Gs1DataBar, ImageHelper.Png(Barcodes.Gs1DataBar(gtin).ModuleSize(2)));
            Assert.Equal("01" + gtin + CheckDigit(gtin), result.Text);
        }
    }

    [Theory]
    [InlineData("0950110153000")]
    [InlineData("0000000000000")]
    [InlineData("1999999999999")]
    [InlineData("15012345678907")]
    public void ReadsLimited(string gtin)
    {
        var expected = gtin.Length == 13 ? gtin + CheckDigit(gtin) : gtin;
        var result = ReadAs(BarcodeType.Gs1DataBarLimited, ImageHelper.Png(Barcodes.Gs1DataBarLimited(gtin).ModuleSize(2)));
        Assert.Equal("01" + expected, result.Text);
    }

    [Fact]
    public void ReadsManyLimitedValues()
    {
        var random = new Random(6);
        for (var i = 0; i < 40; i++)
        {
            var gtin = random.Next(2) + string.Concat(Enumerable.Range(0, 12).Select(_ => (char)('0' + random.Next(10))));
            var result = ReadAs(BarcodeType.Gs1DataBarLimited, ImageHelper.Png(Barcodes.Gs1DataBarLimited(gtin).ModuleSize(2)));
            Assert.Equal("01" + gtin + CheckDigit(gtin), result.Text);
        }
    }

    [Theory]
    [InlineData("(01)09501101530003")]
    [InlineData("(01)09501101530003(3103)000450(15)261231")]
    [InlineData("(01)09501101530003(10)12345(21)ABCabc-./")]
    [InlineData("(10)ABC123")]
    [InlineData("(21)12345678901234567890")]
    [InlineData("(01)09501101530003(3922)1123(17)260630(10)LOT-7")]
    [InlineData("(8020)ab&c%+_?(21)1")]
    [InlineData("(10)ab(21)12")]
    [InlineData("(10)A(21)12")]
    [InlineData("(01)09501101530003(91)77777777777777777777777777777777777777777777777777777777")]
    public void ReadsExpanded(string value)
    {
        var result = ReadAs(BarcodeType.Gs1DataBarExpanded, ImageHelper.Png(Barcodes.Gs1DataBarExpanded(value).ModuleSize(2)));
        Assert.Equal(value, result.Gs1Text);
    }

    [Fact]
    public void ReadsEveryExpandedLength()
    {
        for (var length = 1; length <= 60; length += 3)
        {
            var value = "(91)" + string.Concat(Enumerable.Range(0, length).Select(i => "AB12cd-"[i % 7]));
            BarcodeBuilder builder;
            try
            {
                builder = Barcodes.Gs1DataBarExpanded(value).ModuleSize(2);
                builder.Encode();
            }
            catch (ArgumentException)
            {
                break;
            }

            Assert.Equal(value, ReadAs(BarcodeType.Gs1DataBarExpanded, ImageHelper.Png(builder)).Gs1Text);
        }
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(17)]
    [InlineData(-40)]
    public void ReadsTurned(double degrees)
    {
        var omni = ImageHelper.Rotate(ImageHelper.Png(Barcodes.Gs1DataBar("0950110153000").ModuleSize(3).Height(40)), degrees);
        Assert.Equal("0109501101530003", ReadAs(BarcodeType.Gs1DataBar, omni).Text);
        var expanded = ImageHelper.Rotate(ImageHelper.Png(Barcodes.Gs1DataBarExpanded("(01)09501101530003(10)TURNED").ModuleSize(3).Height(40)), degrees);
        Assert.Equal("(01)09501101530003(10)TURNED", ReadAs(BarcodeType.Gs1DataBarExpanded, expanded).Gs1Text);
    }

    [Fact]
    public void ReadsScaledWithNoiseAndJpeg()
    {
        var noisy = ImageHelper.Noise(ImageHelper.Scale(ImageHelper.Png(Barcodes.Gs1DataBarLimited("0950110153000").ModuleSize(2)), 1.7), 40);
        Assert.Equal("0109501101530003", ReadAs(BarcodeType.Gs1DataBarLimited, noisy).Text);
        var jpeg = BarcodeImage.Decode(Barcodes.Gs1DataBarExpanded("(01)09501101530003(17)261231").ModuleSize(3).ToJpeg());
        Assert.Equal("(01)09501101530003(17)261231", ReadAs(BarcodeType.Gs1DataBarExpanded, jpeg).Gs1Text);
    }

    [Fact]
    public void ReadsWithDefaultOptions()
    {
        Assert.Equal(BarcodeType.Gs1DataBar, BarcodeReader.Read(Barcodes.Gs1DataBar("0950110153000").ToPng())!.Type);
        Assert.Equal(BarcodeType.Gs1DataBarLimited, BarcodeReader.Read(Barcodes.Gs1DataBarLimited("0950110153000").ToPng())!.Type);
        Assert.Equal(BarcodeType.Gs1DataBarExpanded, BarcodeReader.Read(Barcodes.Gs1DataBarExpanded("(10)DEFAULT").ToPng())!.Type);
    }

    // Encodation methods other than 1 and 2, which this library's encoder does not write: bits built by hand.
    [Theory]
    [InlineData("0100", "(01)90012345678908(3103)001750")]
    [InlineData("0101", "(01)90012345678908(3202)000156")]
    [InlineData("0101+", "(01)90012345678908(3203)002850")]
    [InlineData("0111000", "(01)90012345678908(3102)012233(11)100312")]
    [InlineData("0111001", "(01)90012345678908(3201)001575")]
    [InlineData("01100", "(01)90012345678908(3922)1234")]
    [InlineData("01101", "(01)90012345678908(3930)0811000")]
    public void ParsesCompressedMethods(string method, string expected)
    {
        var bits = new List<bool>();
        void Add(int value, int length)
        {
            for (var i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        void Header(string h)
        {
            foreach (var c in h) bits.Add(c == '1');
        }

        void Gtin()
        {
            foreach (var group in new[] { 1, 234, 567, 890 }) Add(group, 10); // indicator 9 implied: 9 001234567890 (8)
        }

        Add(0, 1); // linkage
        switch (method)
        {
            case "0100":
                Header("0100"); Gtin(); Add(1750, 15);
                break;
            case "0101":
                Header("0101"); Gtin(); Add(156, 15);
                break;
            case "0101+":
                Header("0101"); Gtin(); Add(10000 + 2850, 15);
                break;
            case "0111000":
                Header("0111000"); Gtin(); Add(2 * 100000 + 12233, 20); Add((10 * 12 + 2) * 32 + 12, 16);
                break;
            case "0111001":
                Header("0111001"); Gtin(); Add(1 * 100000 + 1575, 20); Add(38400, 16);
                break;
            case "01100":
                Header("01100"); Header("00"); Gtin(); Add(2, 2);
                Add(1 * 11 + 2 + 8, 7); Add(3 * 11 + 4 + 8, 7); // "12", "34"
                break;
            default:
                Header("01101"); Header("00"); Gtin(); Add(0, 2); Add(81, 10);
                Add(1 * 11 + 0 + 8, 7); Add(0 * 11 + 0 + 8, 7); // "10", "00"
                break;
        }

        while (bits.Count % 12 != 0) bits.Add(false);
        var symbolCharacters = bits.Count / 12 + 1;

        // Fix up the variable length symbol field where the method has one.
        if (method is "01100" or "01101")
        {
            bits[6] = symbolCharacters % 2 == 1;
            bits[7] = symbolCharacters > 14;
        }

        var text = DataBarExpandedDecoder.Parse(bits.ToArray(), symbolCharacters);
        Assert.NotNull(text);
        Assert.Equal(expected, TerraFluent.Barcode.Reader.Common.Gs1.HumanReadable(text!));
    }

    private static char CheckDigit(string digits) => DataBarDecoder.CheckDigit(digits);
}
