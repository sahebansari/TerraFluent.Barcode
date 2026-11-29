using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.MaxiCode;

/// <summary>
/// Finds MaxiCode symbols (ISO/IEC 16023) at any rotation, mirrored or not. A line through the
/// bullseye crosses its three dark rings as five equal runs either side of a wider light
/// centre. The ring edges, measured in many directions, give the centre and the module size;
/// the orientation modules beside the bullseye give the rotation; the 884 hexagons are then
/// sampled on their offset-row grid and the codewords corrected and decoded.
/// </summary>
internal static class MaxiCodeReader
{
    private const int Columns = 30;
    private const int Rows = 33;
    private const short Dark = -2, Light = -1;

    private static readonly double RowPitch = Math.Sqrt(3) / 2;
    private static readonly double CentreY = 16 * RowPitch + 1 / Math.Sqrt(3);
    private const double CentreX = 14.5;

    // The ring edges' radii in modules: light centre, then three dark rings with light between.
    private static readonly double[] EdgeRadii = { 0.6, 1.34, 2.08, 2.82, 3.56 };

    private static readonly short[] Placement = BuildPlacement();

    // The modules that are always dark: the orientation patterns and the top right corner.
    private static readonly (int Row, int Col)[] DarkModules = Enumerable.Range(0, Placement.Length)
        .Where(i => Placement[i] == Dark).Select(i => (i / Columns, i % Columns)).ToArray();

    public static List<BarcodeResult> Read(BitImage image, bool tryHarder, bool all)
    {
        var results = new List<BarcodeResult>();
        var tried = new HashSet<(int, int)>();
        var step = tryHarder ? 1 : Math.Max(1, Math.Min(image.Width, image.Height) / 300.0);
        foreach (var line in ScanLine.Lines(image, 0, step))
        {
            var runs = line.Runs;
            for (var i = 1; i + 10 < line.Count; i += 2)
            {
                double sum = 0;
                for (var k = 0; k < 11; k++) if (k != 5) sum += runs[i + k];
                var u = sum / 10;
                if (u < 1) continue;
                var ok = true;
                for (var k = 1; k < 10 && ok; k++) if (k != 5) ok = runs[i + k] > u * 0.5 && runs[i + k] < u * 1.6;
                if (!ok || runs[i] < u * 0.5 || runs[i + 10] < u * 0.5) continue;
                if (runs[i + 5] < u * 1.1 || runs[i + 5] > u * 2.8) continue;

                var centre = line.At(line.Positions[i + 5] + (runs[i + 5] - 1) / 2.0);

                // One attempt per bullseye: remember centres on a grid of about a ring's width.
                var cell = Math.Max(2, u * 1.5);
                var key = ((int)(centre.X / cell), (int)(centre.Y / cell));
                if (!tried.Add(key)) continue;
                var result = TryBullseye(image, centre, u / 0.74);
                if (result is null || results.Any(r => r.Text == result.Text)) continue;
                results.Add(result);
                if (!all) return results;
            }
        }

        return results;
    }

    private static BarcodeResult? TryBullseye(BitImage image, Point centre, double module)
    {
        // Measure the ring edges in 16 directions; refine the centre from opposite pairs, then the module size.
        for (var pass = 0; pass < 2; pass++)
        {
            var edges = new double[16][];
            for (var d = 0; d < 16; d++)
            {
                var angle = Math.PI * d / 8;
                var measured = Edges(image, centre, new Point(Math.Cos(angle), Math.Sin(angle)), module * 4.2);
                if (measured is null) return null;
                edges[d] = measured;
            }

            var shift = new Point(0, 0);
            double num = 0, den = 0;
            for (var d = 0; d < 8; d++)
            {
                var angle = Math.PI * d / 8;
                var direction = new Point(Math.Cos(angle), Math.Sin(angle));
                double offset = 0;
                for (var k = 0; k < EdgeRadii.Length; k++) offset += (edges[d][k] - edges[d + 8][k]) / 2;
                shift += direction * (offset / EdgeRadii.Length / 4); // each axis is measured by four direction pairs
            }

            centre += shift;
            for (var d = 0; d < 16; d++)
            {
                for (var k = 0; k < EdgeRadii.Length; k++)
                {
                    num += edges[d][k] * EdgeRadii[k];
                    den += EdgeRadii[k] * EdgeRadii[k];
                }
            }

            module = num / den;
            for (var d = 0; d < 16; d++)
            {
                for (var k = 0; k < EdgeRadii.Length; k++)
                {
                    if (Math.Abs(edges[d][k] - module * EdgeRadii[k]) > module * 0.45) return null;
                }
            }
        }

        // Rotation: where the always-dark modules all land on dark, mirrored or not.
        var candidates = new List<(double Score, double Angle, bool Mirrored)>();
        foreach (var mirrored in new[] { false, true })
        {
            for (var degree = 0.0; degree < 360; degree += 1)
            {
                var angle = degree * Math.PI / 180;
                var score = DarkModules.Count(m => Sample(image, centre, module, angle, mirrored, m.Row, m.Col));
                if (score >= DarkModules.Length - 2) candidates.Add((score, angle, mirrored));
            }
        }

        foreach (var (_, angle, mirrored) in candidates.OrderByDescending(c => c.Score).Take(12))
        {
            for (var fine = -0.6; fine <= 0.6; fine += 0.3)
            {
                foreach (var scale in new[] { 1.0, 0.985, 1.015, 0.97, 1.03 })
                {
                    var a = angle + fine * Math.PI / 180;
                    var m = module * scale;
                    var bits = new bool[Rows * Columns];
                    for (var row = 0; row < Rows; row++)
                    {
                        for (var col = 0; col < Columns; col++) bits[row * Columns + col] = Sample(image, centre, m, a, mirrored, row, col);
                    }

                    var decoded = Decode(bits);
                    if (decoded is null) continue;
                    var corners = new[] { (0.0, 0.0), (Columns + 0.5, 0.0), (Columns + 0.5, 32 * RowPitch + 2 / Math.Sqrt(3)), (0.0, 32 * RowPitch + 2 / Math.Sqrt(3)) }
                        .Select(c => ToImage(centre, m, a, mirrored, c.Item1, c.Item2))
                        .Select(p => new BarcodePoint((float)p.X, (float)p.Y))
                        .ToList();
                    return new BarcodeResult(BarcodeType.MaxiCode, decoded.Text, decoded.Bytes, decoded.SymbologyIdentifier, corners)
                    {
                        ErrorsCorrected = decoded.ErrorsCorrected,
                    };
                }
            }
        }

        return null;
    }

    /// <summary>The distances from <paramref name="centre"/> to the first five ring edges along <paramref name="direction"/>, or <c>null</c>.</summary>
    private static double[]? Edges(BitImage image, Point centre, Point direction, double limit)
    {
        var edges = new double[EdgeRadii.Length];
        var found = 0;
        var dark = image.Sample(centre.X, centre.Y) ?? true;
        if (dark) return null; // the centre is light
        const double Step = 0.25;
        for (var t = Step; t < limit && found < edges.Length; t += Step)
        {
            var p = centre + direction * t;
            var v = image.Sample(p.X, p.Y);
            if (v is null) return null;
            if (v == dark) continue;
            edges[found++] = t - Step / 2;
            dark = v.Value;
        }

        return found == edges.Length ? edges : null;
    }

    /// <summary>The image point of a symbol position (x along the rows, y down, in modules from the top left).</summary>
    private static Point ToImage(Point centre, double module, double angle, bool mirrored, double x, double y)
    {
        var dx = x - CentreX;
        var dy = y - CentreY;
        if (mirrored) dx = -dx;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        return centre + new Point(dx * cos - dy * sin, dx * sin + dy * cos) * module;
    }

    private static bool Sample(BitImage image, Point centre, double module, double angle, bool mirrored, int row, int col)
    {
        var p = ToImage(centre, module, angle, mirrored, col + 0.5 + 0.5 * (row & 1), row * RowPitch + 1 / Math.Sqrt(3));
        return image.Sample(p.X, p.Y) ?? false;
    }

    private static MaxiCodeDecoder.Decoded? Decode(bool[] modules)
    {
        var codewords = new int[144];
        for (var i = 0; i < modules.Length; i++)
        {
            int bit = Placement[i];
            if (bit >= 0 && modules[i]) codewords[bit / 6] |= 1 << (5 - bit % 6);
        }

        return MaxiCodeDecoder.Decode(codewords);
    }

    /// <summary>
    /// The module sequence of ISO/IEC 16023: codewords 20-135 fill 2 x 3 blocks of
    /// modules in rows of blocks that alternate direction, around the centre; codewords
    /// 136-143 run down the right-hand column; codewords 0-19 (the primary message)
    /// surround the bullseye.
    /// </summary>
    private static short[] BuildPlacement()
    {
        var grid = new short[Columns * Rows];
        for (var i = 0; i < grid.Length; i++) grid[i] = Light;
        void Put(int row, int col, int bit) => grid[row * Columns + col] = (short)bit;

        // A standard block: bits 0-5 at (r, c+1), (r, c), (r+1, c+1), (r+1, c), (r+2, c+1), (r+2, c).
        void Block(int codeword, int row, int col)
        {
            for (var b = 0; b < 6; b++) Put(row + b / 2, col + 1 - b % 2, codeword * 6 + b);
        }

        var next = 20;
        for (var band = 0; band < 11; band++)
        {
            var row = band * 3;
            for (var step = 0; step < 14; step++)
            {
                var col = band % 2 == 0 ? step * 2 : 26 - step * 2;
                var centre = band is >= 3 and <= 7 && col >= (band is 3 or 7 ? 8 : 6) && col <= 20;
                if (!centre) Block(next++, row, col);
            }
        }

        for (var codeword = 136; codeword < 144; codeword++)
        {
            var row = 1 + (codeword - 136) * 4;
            int[] dRow = { 0, 1, 1, 2, 3, 3 }, dCol = { 28, 29, 28, 28, 29, 28 };
            for (var b = 0; b < 6; b++) Put(row + dRow[b], dCol[b], codeword * 6 + b);
        }

        // Primary message codewords 9-19 are standard blocks beside the bullseye.
        int[,] inner = { { 12, 8 }, { 18, 8 }, { 21, 18 }, { 21, 8 }, { 9, 8 }, { 12, 20 }, { 18, 20 }, { 18, 6 }, { 12, 6 }, { 9, 20 }, { 21, 20 } };
        for (var i = 0; i < inner.GetLength(0); i++) Block(9 + i, inner[i, 0], inner[i, 1]);

        // Codewords 0-8 wrap around the bullseye and orientation modules: (row, column) of bits 0-5 of each.
        int[] irregular =
        {
            15, 19, 17, 19, 9, 16, 10, 16, 11, 17, 11, 16,
            22, 13, 22, 12, 23, 13, 23, 12, 21, 17, 22, 16,
            9, 13, 9, 12, 10, 13, 10, 12, 12, 10, 20, 10,
            20, 18, 12, 19, 12, 18, 13, 19, 13, 18, 14, 19,
            23, 15, 23, 14, 18, 19, 19, 19, 19, 18, 20, 19,
            15, 8, 17, 8, 21, 10, 23, 11, 22, 15, 22, 14,
            9, 15, 9, 14, 10, 15, 10, 14, 10, 10, 11, 10,
            17, 21, 9, 19, 9, 18, 10, 19, 11, 19, 11, 18,
            15, 6, 16, 6, 17, 7, 17, 6, 15, 21, 15, 20,
        };
        for (var bit = 0; bit < 54; bit++) Put(irregular[bit * 2], irregular[bit * 2 + 1], bit);

        // Orientation: always-dark modules (the light ones keep the default).
        int[] dark = { 0, 28, 0, 29, 9, 10, 9, 11, 10, 11, 15, 7, 16, 8, 16, 20, 17, 20, 22, 10, 23, 10, 22, 17, 23, 17 };
        for (var i = 0; i < dark.Length; i += 2) Put(dark[i], dark[i + 1], Dark);
        return grid;
    }
}
