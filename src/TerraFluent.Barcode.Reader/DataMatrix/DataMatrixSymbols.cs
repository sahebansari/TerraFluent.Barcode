namespace TerraFluent.Barcode.Reader.DataMatrix;

/// <summary>Data Matrix ECC 200 symbol sizes (ISO/IEC 16022 Table 7).</summary>
internal sealed class DataMatrixSymbol
{
    private DataMatrixSymbol(int rows, int cols, int regionRows, int regionCols, int dataCodewords, int eccCodewords, int blocks)
    {
        Rows = rows;
        Cols = cols;
        RegionRows = regionRows;
        RegionCols = regionCols;
        DataCodewords = dataCodewords;
        EccCodewords = eccCodewords;
        Blocks = blocks;
    }

    public int Rows { get; }
    public int Cols { get; }
    public int RegionRows { get; }
    public int RegionCols { get; }
    public int DataCodewords { get; }
    public int EccCodewords { get; }
    public int Blocks { get; }

    /// <summary>Data region height and width, in modules (without the finder and timing edges).</summary>
    public int RegionHeight => Rows / RegionRows - 2;
    public int RegionWidth => Cols / RegionCols - 2;

    public static readonly DataMatrixSymbol[] All =
    {
        new(10, 10, 1, 1, 3, 5, 1), new(12, 12, 1, 1, 5, 7, 1), new(8, 18, 1, 1, 5, 7, 1),
        new(14, 14, 1, 1, 8, 10, 1), new(8, 32, 1, 2, 10, 11, 1), new(16, 16, 1, 1, 12, 12, 1),
        new(12, 26, 1, 1, 16, 14, 1), new(18, 18, 1, 1, 18, 14, 1), new(20, 20, 1, 1, 22, 18, 1),
        new(12, 36, 1, 2, 22, 18, 1), new(22, 22, 1, 1, 30, 20, 1), new(16, 36, 1, 2, 32, 24, 1),
        new(24, 24, 1, 1, 36, 24, 1), new(26, 26, 1, 1, 44, 28, 1), new(16, 48, 1, 2, 49, 28, 1),
        new(32, 32, 2, 2, 62, 36, 1), new(36, 36, 2, 2, 86, 42, 1), new(40, 40, 2, 2, 114, 48, 1),
        new(44, 44, 2, 2, 144, 56, 1), new(48, 48, 2, 2, 174, 68, 1), new(52, 52, 2, 2, 204, 84, 2),
        new(64, 64, 4, 4, 280, 112, 2), new(72, 72, 4, 4, 368, 144, 4), new(80, 80, 4, 4, 456, 192, 4),
        new(88, 88, 4, 4, 576, 224, 4), new(96, 96, 4, 4, 696, 272, 4), new(104, 104, 4, 4, 816, 336, 6),
        new(120, 120, 6, 6, 1050, 408, 6), new(132, 132, 6, 6, 1304, 496, 8), new(144, 144, 6, 6, 1558, 620, 10),
    };

    public static DataMatrixSymbol? Find(int rows, int cols) => All.FirstOrDefault(s => s.Rows == rows && s.Cols == cols);
}
