using System.Globalization;

namespace TerraFluent.Barcode.Reader;

/// <summary>A point in image pixel coordinates: x to the right, y down, (0, 0) at the top-left corner.</summary>
public readonly struct BarcodePoint : IEquatable<BarcodePoint>
{
    /// <summary>Creates a point.</summary>
    public BarcodePoint(float x, float y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Distance from the left edge of the image, in pixels.</summary>
    public float X { get; }

    /// <summary>Distance from the top edge of the image, in pixels.</summary>
    public float Y { get; }

    /// <inheritdoc />
    public bool Equals(BarcodePoint other) => X.Equals(other.X) && Y.Equals(other.Y);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BarcodePoint other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (X.GetHashCode() * 397) ^ Y.GetHashCode();

    /// <summary>The point as <c>(x, y)</c>.</summary>
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.#}, {1:0.#})", X, Y);

    /// <summary>Whether two points are equal.</summary>
    public static bool operator ==(BarcodePoint left, BarcodePoint right) => left.Equals(right);

    /// <summary>Whether two points differ.</summary>
    public static bool operator !=(BarcodePoint left, BarcodePoint right) => !left.Equals(right);
}
