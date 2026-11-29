using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Locates QR codes from triples of finder patterns, maps the module grid with a
/// perspective transform (anchored on the bottom-right alignment pattern when there
/// is one), samples it and decodes it.
/// </summary>
internal static class QrReader
{
    private const int MaxCandidates = 24;

    public static List<BarcodeResult> Read(BitImage image, bool tryHarder, bool all)
    {
        var results = new List<BarcodeResult>();
        var found = FinderPatternFinder.Find(image, tryHarder);
        if (found.Count < 3) return results;

        // Prefer patterns seen on several rows; keep single sightings only when needed.
        var strong = found.Where(c => c.Count >= 2).ToList();
        var candidates = (strong.Count >= 3 ? strong : found)
            .OrderByDescending(c => c.Count)
            .Take(MaxCandidates)
            .ToList();

        var triples = new List<(double Score, FinderPatternFinder.Candidate A, FinderPatternFinder.Candidate B, FinderPatternFinder.Candidate C)>();
        for (var i = 0; i < candidates.Count; i++)
        {
            for (var j = i + 1; j < candidates.Count; j++)
            {
                for (var k = j + 1; k < candidates.Count; k++)
                {
                    var t = Orient(candidates[i], candidates[j], candidates[k]);
                    if (t is not null) triples.Add(t.Value);
                }
            }
        }

        var used = new HashSet<FinderPatternFinder.Candidate>();
        foreach (var (_, a, b, c) in triples.OrderBy(t => t.Score))
        {
            if (used.Contains(a) || used.Contains(b) || used.Contains(c)) continue;
            var result = TryDecode(image, a, b, c);
            if (result is null) continue;
            results.Add(result);
            if (!all) break;
            used.Add(a);
            used.Add(b);
            used.Add(c);
        }

        return results;
    }

    /// <summary>
    /// Orders three finder patterns as top-left (the right-angle corner), top-right and
    /// bottom-left, and scores how close they are to an isosceles right triangle of
    /// equal-sized patterns; <c>null</c> if they cannot be one QR code.
    /// </summary>
    private static (double, FinderPatternFinder.Candidate, FinderPatternFinder.Candidate, FinderPatternFinder.Candidate)? Orient(
        FinderPatternFinder.Candidate p, FinderPatternFinder.Candidate q, FinderPatternFinder.Candidate r)
    {
        var sizes = new[] { p.ModuleSize, q.ModuleSize, r.ModuleSize };
        if (sizes.Max() > sizes.Min() * 1.5) return null;

        double pq = Distance(p, q), pr = Distance(p, r), qr = Distance(q, r);
        FinderPatternFinder.Candidate a, b, c;
        double legB, legC, hyp;
        if (qr >= pq && qr >= pr) { a = p; b = q; c = r; legB = pq; legC = pr; hyp = qr; }
        else if (pr >= pq && pr >= qr) { a = q; b = p; c = r; legB = pq; legC = qr; hyp = pr; }
        else { a = r; b = p; c = q; legB = pr; legC = qr; hyp = pq; }

        var module = sizes.Average();
        if (Math.Min(legB, legC) / module < 12) return null; // version 1 has 14 modules between centres
        if (Math.Max(legB, legC) / module > 180) return null;
        var legRatio = Math.Max(legB, legC) / Math.Min(legB, legC);
        if (legRatio > 1.5) return null;
        var pythagoras = Math.Abs(hyp * hyp - (legB * legB + legC * legC)) / (hyp * hyp);
        if (pythagoras > 0.3) return null;

        // In image coordinates (y down) top-right x bottom-left turns clockwise: positive cross product.
        var cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (cross < 0) (b, c) = (c, b);

        var score = (legRatio - 1) + pythagoras + (sizes.Max() / sizes.Min() - 1);
        return (score, a, b, c);
    }

    private static double Distance(FinderPatternFinder.Candidate a, FinderPatternFinder.Candidate b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static BarcodeResult? TryDecode(BitImage image, FinderPatternFinder.Candidate tl, FinderPatternFinder.Candidate tr, FinderPatternFinder.Candidate bl)
    {
        var module = (tl.ModuleSize + tr.ModuleSize + bl.ModuleSize) / 3;
        var estimate = (Distance(tl, tr) + Distance(tl, bl)) / 2 / module + 7;
        var size = (int)Math.Round(estimate);
        size = (size % 4) switch { 0 => size + 1, 2 => size - 1, 3 => size + 2, _ => size };

        var tried = new HashSet<int>();
        foreach (var candidateSize in new[] { size, size - 4, size + 4 })
        {
            if (candidateSize < 21 || candidateSize > 177 || !tried.Add(candidateSize)) continue;
            var result = TryDecodeSize(image, tl, tr, bl, candidateSize, module, allowVersionFix: true);
            if (result is not null) return result;
        }

        return null;
    }

    private static BarcodeResult? TryDecodeSize(BitImage image, FinderPatternFinder.Candidate tl, FinderPatternFinder.Candidate tr, FinderPatternFinder.Candidate bl, int size, double module, bool allowVersionFix)
    {
        var transform = BuildTransform(image, tl, tr, bl, size, module);
        var grid = Sample(image, transform, size);
        if (grid is null) return null;

        if (allowVersionFix && size >= 45)
        {
            var version = QrGridDecoder.ReadVersion(grid, size) ?? QrGridDecoder.ReadVersion(Transpose(grid, size), size);
            if (version is int v && v * 4 + 17 != size)
            {
                return TryDecodeSize(image, tl, tr, bl, v * 4 + 17, module, allowVersionFix: false);
            }
        }

        // A mirrored code (printed through the back, or flipped in software) reads transposed.
        foreach (var mirrored in new[] { false, true })
        {
            var g = mirrored ? Transpose(grid, size) : grid;
            var decoded = QrGridDecoder.Decode(g, size);
            if (decoded is null) continue;
            var parsed = QrBitstreamParser.Parse(decoded.Data, decoded.Version);
            if (parsed is null) continue;

            var corners = new List<BarcodePoint>(4);
            var moduleCorners = mirrored
                ? new[] { (0.0, 0.0), (0.0, (double)size), ((double)size, (double)size), ((double)size, 0.0) }
                : new[] { (0.0, 0.0), ((double)size, 0.0), ((double)size, (double)size), (0.0, (double)size) };
            foreach (var (mx, my) in moduleCorners)
            {
                var (x, y) = transform.Transform(mx, my);
                corners.Add(new BarcodePoint((float)x, (float)y));
            }

            return new BarcodeResult(BarcodeType.QrCode, parsed.Text, parsed.Bytes, parsed.SymbologyIdentifier, corners)
            {
                IsGs1 = parsed.IsGs1,
                QrVersion = decoded.Version,
                QrErrorCorrection = decoded.Level,
                ErrorsCorrected = decoded.ErrorsCorrected,
            };
        }

        return null;
    }

    /// <summary>Maps module coordinates (x right, y down, 0 to size) to image pixels.</summary>
    private static PerspectiveTransform BuildTransform(BitImage image, FinderPatternFinder.Candidate tl, FinderPatternFinder.Candidate tr, FinderPatternFinder.Candidate bl, int size, double module)
    {
        var far = size - 3.5;

        // Without an alignment pattern, complete the parallelogram.
        double brX = tr.X + bl.X - tl.X, brY = tr.Y + bl.Y - tl.Y, brModule = far;
        if (size > 21)
        {
            // Bottom-right alignment pattern centre: module (size - 7) + 0.5 on both axes.
            var target = size - 6.5;
            var f = (target - 3.5) / (far - 3.5);
            var expectedX = tl.X + f * (tr.X - tl.X) + f * (bl.X - tl.X);
            var expectedY = tl.Y + f * (tr.Y - tl.Y) + f * (bl.Y - tl.Y);
            var alignment = AlignmentPatternFinder.Find(image, expectedX, expectedY, module);
            if (alignment is not null)
            {
                brX = alignment.Value.X;
                brY = alignment.Value.Y;
                brModule = target;
            }
        }

        return PerspectiveTransform.QuadrilateralToQuadrilateral(
            3.5, 3.5, far, 3.5, brModule, brModule, 3.5, far,
            tl.X, tl.Y, tr.X, tr.Y, brX, brY, bl.X, bl.Y);
    }

    private static bool[]? Sample(BitImage image, PerspectiveTransform transform, int size)
    {
        var grid = new bool[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var (px, py) = transform.Transform(x + 0.5, y + 0.5);
                if (px < -1 || py < -1 || px > image.Width + 1 || py > image.Height + 1 || double.IsNaN(px) || double.IsNaN(py)) return null;
                var clampedX = Math.Min(image.Width - 1, Math.Max(0, (int)px));
                var clampedY = Math.Min(image.Height - 1, Math.Max(0, (int)py));
                grid[y * size + x] = image[clampedX, clampedY];
            }
        }

        return grid;
    }

    private static bool[] Transpose(bool[] grid, int size)
    {
        var t = new bool[grid.Length];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++) t[x * size + y] = grid[y * size + x];
        }

        return t;
    }
}
