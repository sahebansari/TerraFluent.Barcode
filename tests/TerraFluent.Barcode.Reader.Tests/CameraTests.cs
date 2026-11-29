namespace TerraFluent.Barcode.Reader.Tests;

/// <summary>Symbols as a phone camera sees them: in perspective, slightly blurred, unevenly lit and noisy.</summary>
public class CameraTests
{
    public static IEnumerable<object[]> Symbols() => new[]
    {
        new object[] { BarcodeType.QrCode, "https://example.com/camera?q=perspective" },
        new object[] { BarcodeType.MicroQrCode, "CAMERA 42" },
        new object[] { BarcodeType.RectangularMicroQrCode, "Camera rMQR" },
        new object[] { BarcodeType.DataMatrix, "Data Matrix through a camera" },
        new object[] { BarcodeType.Aztec, "Aztec through a camera" },
        new object[] { BarcodeType.Pdf417, "PDF417 through a camera lens" },
        new object[] { BarcodeType.MaxiCode, "MaxiCode camera" },
        new object[] { BarcodeType.Code128, "CAMERA-128" },
        new object[] { BarcodeType.Ean13, "590123412345" },
        new object[] { BarcodeType.Code39, "CAMERA39" },
        new object[] { BarcodeType.Gs1DataBar, "0950110153000" }, // read as 01 and the GTIN-14
        new object[] { BarcodeType.IntelligentMail, "01234567094987654321" },
    };

    [Theory]
    [MemberData(nameof(Symbols))]
    public void ReadsCameraImages(BarcodeType type, string value)
    {
        var builder = Barcodes.Create(type, value).ModuleSize(type is BarcodeType.MaxiCode ? 8 : 5);
        var image = ImageHelper.Camera(ImageHelper.Png(builder));
        var result = BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = new[] { type }, TryHarder = true });
        Assert.True(result is not null, $"No {type} found.");
        Assert.Contains(value, result!.Text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Symbols))]
    public void ReadsCameraImagesWithDefaultOptions(BarcodeType type, string value)
    {
        var builder = Barcodes.Create(type, value).ModuleSize(type is BarcodeType.MaxiCode ? 8 : 5);
        // Evenly lit: one global threshold must suit the whole image. Uneven light takes TryHarder.
        var image = ImageHelper.Camera(ImageHelper.Png(builder), tilt: 0.1, gradient: 15);
        var result = BarcodeReader.Read(image, new BarcodeReaderOptions { Formats = new[] { type } });
        Assert.True(result is not null, $"No {type} found.");
        Assert.Contains(value, result!.Text, StringComparison.Ordinal);
    }
}
