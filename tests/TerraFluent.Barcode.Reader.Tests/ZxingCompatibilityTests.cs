using ZXing;

namespace TerraFluent.Barcode.Reader.Tests;

/// <summary>Reads codes drawn by ZXing.Net's encoders.</summary>
public class ZxingCompatibilityTests
{
    [Theory]
    [InlineData("Hello from ZXing")]
    [InlineData("1234567890123456789012345678901234567890")]
    [InlineData("MIXED CASE and digits 12345")]
    [InlineData("UTF-8: Grüße, Привет, 你好")]
    public void ReadsZxingQrCodes(string value)
    {
        var image = ZxingImages.QrCode(value, "UTF-8");
        var result = BarcodeReader.Read(image);
        Assert.Equal(value, result?.Text);
        Assert.Equal(BarcodeType.QrCode, result!.Type);
    }

    [Fact]
    public void ReadsZxingQrCodesAtEveryLevel()
    {
        var levels = new[]
        {
            ZXing.QrCode.Internal.ErrorCorrectionLevel.L, ZXing.QrCode.Internal.ErrorCorrectionLevel.M,
            ZXing.QrCode.Internal.ErrorCorrectionLevel.Q, ZXing.QrCode.Internal.ErrorCorrectionLevel.H,
        };
        var value = string.Concat(Enumerable.Repeat("ZXing level test ", 20));
        foreach (var level in levels)
        {
            Assert.Equal(value, BarcodeReader.Read(ZxingImages.QrCode(value, level: level))?.Text);
        }
    }

    [Fact]
    public void ReadsZxingGs1QrCode()
    {
        var image = ZxingImages.Draw(BarcodeFormat.QR_CODE, "01095011015300031725010110ABC123", 0, 0, o => o.GS1Format = true);
        var result = BarcodeReader.Read(image);
        Assert.NotNull(result);
        Assert.True(result!.IsGs1);
        Assert.Equal("]Q3", result.SymbologyIdentifier);
        Assert.Equal("01095011015300031725010110ABC123", result.Text);
    }

    [Theory]
    [InlineData(BarcodeFormat.CODE_128, BarcodeType.Code128, "Zxing Code 128 test", "Zxing Code 128 test")]
    [InlineData(BarcodeFormat.CODE_128, BarcodeType.Code128, "123456789012", "123456789012")]
    [InlineData(BarcodeFormat.CODE_39, BarcodeType.Code39, "ZXING-39", "ZXING-39")]
    [InlineData(BarcodeFormat.EAN_13, BarcodeType.Ean13, "4006381333931", "4006381333931")]
    [InlineData(BarcodeFormat.EAN_8, BarcodeType.Ean8, "40123455", "40123455")]
    [InlineData(BarcodeFormat.UPC_A, BarcodeType.UpcA, "725272730706", "725272730706")]
    [InlineData(BarcodeFormat.ITF, BarcodeType.Itf, "0123456789", "0123456789")]
    [InlineData(BarcodeFormat.CODABAR, BarcodeType.Codabar, "A123-456B", "123-456")]
    public void ReadsZxingLinearCodes(BarcodeFormat format, BarcodeType type, string value, string expected)
    {
        var image = ZxingImages.Draw(format, value, 400, 120);
        var result = BarcodeReader.Read(image);
        Assert.NotNull(result);
        Assert.Equal(type, result!.Type);
        Assert.Equal(expected, result.Text);
    }
}
