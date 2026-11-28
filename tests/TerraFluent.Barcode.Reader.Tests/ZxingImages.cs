using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace TerraFluent.Barcode.Reader.Tests;

/// <summary>
/// Codes drawn by ZXing.Net's encoders, which are independent of TerraFluent.Barcode, so
/// the reader is not only tested against the encoder written alongside it.
/// </summary>
internal static class ZxingImages
{
    public static BarcodeImage Draw(BarcodeFormat format, string value, int width = 0, int height = 0, Action<EncodingOptions>? configure = null)
    {
        var options = format == BarcodeFormat.QR_CODE ? new QrCodeEncodingOptions() : new EncodingOptions();
        options.Width = width;
        options.Height = height;
        options.Margin = format == BarcodeFormat.QR_CODE ? 4 : 10;
        configure?.Invoke(options);
        var writer = new BarcodeWriterPixelData { Format = format, Options = options };
        var data = writer.Write(value);
        return BarcodeImage.FromPixels(data.Pixels, data.Width, data.Height, BarcodePixelFormat.Bgra32);
    }

    public static BarcodeImage QrCode(string value, string? characterSet = null, ZXing.QrCode.Internal.ErrorCorrectionLevel? level = null) =>
        Draw(BarcodeFormat.QR_CODE, value, 0, 0, o =>
        {
            var qr = (QrCodeEncodingOptions)o;
            if (characterSet is not null) qr.CharacterSet = characterSet;
            qr.DisableECI = characterSet == "ISO-8859-1";
            if (level is not null) qr.ErrorCorrection = level;
        });
}
