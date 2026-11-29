using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// Scans lines across a thresholded image in both directions, runs each linear decoder over
/// the bar and space widths, and keeps results that several scan lines agree on. Rows and
/// columns are scanned first; if they find nothing, lines along the directions that cross
/// the bars in the image (see <see cref="BarOrientation"/>) find barcodes at any angle, and
/// when trying harder a fan of angles 10 degrees apart as well. A line crossing the bars at an
/// angle sees every width scaled by the same factor, so the decoders work unchanged.
/// </summary>
internal static class LinearReader
{
    private const int AngleSteps = 18; // 10 degrees apart over a half turn

    public static List<BarcodeResult> Read(BitImage image, BarcodeReaderOptions options, bool tryHarder)
    {
        var decoders = new List<ILinearDecoder>();
        if (options.Allows(BarcodeType.Code128) || options.Allows(BarcodeType.Gs1Code128)) decoders.Add(new Code128Decoder());
        if (options.Allows(BarcodeType.Ean13) || options.Allows(BarcodeType.UpcA) || options.Allows(BarcodeType.Ean8)) decoders.Add(new EanUpcDecoder());
        if (options.Allows(BarcodeType.Code39)) decoders.Add(new Code39Decoder());
        if (options.Allows(BarcodeType.Itf) || options.Allows(BarcodeType.Itf14)) decoders.Add(new ItfDecoder());
        if (options.Allows(BarcodeType.Codabar)) decoders.Add(new CodabarDecoder());
        if (options.Allows(BarcodeType.Gs1DataBar) || options.Allows(BarcodeType.Gs1DataBarLimited)) decoders.Add(new DataBarDecoder());
        if (options.Allows(BarcodeType.Gs1DataBarExpanded)) decoders.Add(new DataBarExpandedDecoder());

        var results = new List<BarcodeResult>();
        if (decoders.Count == 0) return results;

        // Rows and columns: about 30 lines each, or every line when trying harder.
        foreach (var vertical in new[] { false, true })
        {
            var across = vertical ? image.Width : image.Height;
            var spacing = tryHarder ? 1 : Math.Max(1, across / 30);
            ScanAngle(image, vertical ? Math.PI / 2 : 0, spacing, decoders, options, results);
        }

        if (results.Count > 0) return results;

        // Then along the directions the bars in the image cross, at any angle.
        var diagonal = Math.Sqrt((double)image.Width * image.Width + (double)image.Height * image.Height);
        var between = Math.Max(1.5, diagonal / (tryHarder ? 200 : 80));
        foreach (var angle in BarOrientation.Angles(image, 4))
        {
            ScanAngle(image, angle, between, decoders, options, results);
        }

        // Trying harder: a fan of angles 10 degrees apart as well.
        if (results.Count > 0 || !tryHarder) return results;
        for (var step = 1; step < AngleSteps; step++)
        {
            if (step == AngleSteps / 2) continue;
            ScanAngle(image, Math.PI * step / AngleSteps, between, decoders, options, results);
        }

        return results;
    }

    private static void ScanAngle(BitImage image, double angle, double spacing, List<ILinearDecoder> decoders, BarcodeReaderOptions options, List<BarcodeResult> results)
    {
        var hits = new Dictionary<(BarcodeType, string, bool), Hit>();
        var scanned = 0;
        foreach (var line in ScanLine.Lines(image, angle, spacing))
        {
            if (line.Length == 0) continue;
            scanned++;
            Decode(line, decoders, options, hits, reversed: false);
            Decode(line.Reversed(), decoders, options, hits, reversed: true);
        }

        var needed = Math.Min(2, scanned);
        foreach (var hit in hits.Values.Where(h => h.Lines >= needed).OrderByDescending(h => h.Lines))
        {
            var result = hit.ToResult();
            if (results.Any(r => r.Type == result.Type && r.Text == result.Text)) continue;
            results.Add(result);
        }
    }

    private static void Decode(ScanLine line, List<ILinearDecoder> decoders, BarcodeReaderOptions options, Dictionary<(BarcodeType, string, bool), Hit> hits, bool reversed)
    {
        foreach (var decoder in decoders)
        {
            var from = 1;
            while (from < line.Count)
            {
                var match = decoder.Decode(line.Runs, line.Count, from, options);
                if (match is null) break;

                var key = (match.Type, match.Text, reversed);
                if (!hits.TryGetValue(key, out var hit)) hits[key] = hit = new Hit(match, line.Step);
                hit.Add(line.At(line.Positions[match.FirstRun]), line.At(line.Positions[match.EndRun] - 1), match.AddOn);
                from = match.EndRun + 1;
            }
        }
    }

    private sealed class Hit
    {
        private readonly LinearMatch _match;
        private readonly Point _along;
        private readonly Point _across;
        private double _minAlong = double.MaxValue, _maxAlong = double.MinValue, _minAcross = double.MaxValue, _maxAcross = double.MinValue;

        public Hit(LinearMatch match, Point readingDirection)
        {
            _match = match;
            _along = readingDirection;
            _across = new Point(-readingDirection.Y, readingDirection.X); // "down" for a barcode read left to right
        }

        public int Lines { get; private set; }

        private readonly Dictionary<string, int> _addOns = new();

        public void Add(Point start, Point end, string? addOn)
        {
            Lines++;
            if (addOn is not null) _addOns[addOn] = _addOns.TryGetValue(addOn, out var n) ? n + 1 : 1;
            foreach (var p in new[] { start, end })
            {
                var along = Point.Dot(p, _along);
                var across = Point.Dot(p, _across);
                _minAlong = Math.Min(_minAlong, along);
                _maxAlong = Math.Max(_maxAlong, along);
                _minAcross = Math.Min(_minAcross, across - 0.5);
                _maxAcross = Math.Max(_maxAcross, across + 0.5);
            }
        }

        public BarcodeResult ToResult()
        {
            // Corners clockwise from the symbol's own top-left.
            Point Corner(double along, double across) => _along * along + _across * across;
            var points = new[]
                {
                    Corner(_minAlong, _minAcross), Corner(_maxAlong, _minAcross), Corner(_maxAlong, _maxAcross), Corner(_minAlong, _maxAcross),
                }
                .Select(p => new BarcodePoint((float)p.X, (float)p.Y))
                .ToList();
            var bytes = System.Text.Encoding.UTF8.GetBytes(_match.Text);
            if (_match.Text.Any(ch => ch > 127 && ch < 256)) bytes = _match.Text.Select(ch => (byte)ch).ToArray();

            // Lines above an add-on (beside its digits) miss it; take the add-on most lines that reached it agree on.
            var addOn = _addOns.Where(a => a.Value >= Math.Min(2, Lines)).OrderByDescending(a => a.Value).Select(a => a.Key).FirstOrDefault();
            var id = _match.SymbologyIdentifier == "]E3" && addOn is null ? "]E0" : addOn is not null ? "]E3" : _match.SymbologyIdentifier;
            return new BarcodeResult(_match.Type, _match.Text, bytes, id, points) { IsGs1 = _match.IsGs1, AddOn = addOn };
        }
    }
}
