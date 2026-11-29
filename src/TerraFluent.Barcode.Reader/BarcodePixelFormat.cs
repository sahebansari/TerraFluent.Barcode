namespace TerraFluent.Barcode.Reader;

/// <summary>The layout of a raw pixel buffer passed to <see cref="BarcodeImage.FromPixels"/>.</summary>
public enum BarcodePixelFormat
{
    /// <summary>One byte per pixel: luminance, 0 = black, 255 = white.</summary>
    Gray8,

    /// <summary>Three bytes per pixel: red, green, blue.</summary>
    Rgb24,

    /// <summary>Three bytes per pixel: blue, green, red (the layout of Windows bitmaps).</summary>
    Bgr24,

    /// <summary>Four bytes per pixel: red, green, blue, alpha. Transparent pixels count as white.</summary>
    Rgba32,

    /// <summary>Four bytes per pixel: blue, green, red, alpha. Transparent pixels count as white.</summary>
    Bgra32,
}
