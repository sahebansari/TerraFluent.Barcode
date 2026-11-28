using TerraFluent.Barcode.Reader.Imaging;

namespace TerraFluent.Barcode.Reader.Linear;

/// <summary>
/// Scans rows (and columns, for barcodes turned 90 degrees) of a thresholded image in
/// both directions, runs each linear decoder over the bar and space widths, and keeps
/// results that several scan lines agree on.
/// </summary>
internal static class LinearReader
{
    public static List<BarcodeResult> Read(BitImage image, BarcodeReaderOptions options, bool tryHarder)
    {
        var decoders = new List<ILinearDecoder>();
        if (options.Allows(BarcodeType.Code128) || options.Allows(BarcodeType.Gs1Code128)) decoders.Add(new Code128Decoder());
        if (options.Allows(BarcodeType.Ean13) || options.Allows(BarcodeType.UpcA) || options.Allows(BarcodeType.Ean8)) decoders.Add(new EanUpcDecoder());
        if (options.Allows(BarcodeType.Code39)) decoders.Add(new Code39Decoder());
        if (options.Allows(BarcodeType.Itf) || options.Allows(BarcodeType.Itf14)) decoders.Add(new ItfDecoder());
        if (options.Allows(BarcodeType.Codabar)) decoders.Add(new CodabarDecoder());

        var results = new List<BarcodeResult>();
        if (decoders.Count == 0) return results;

        foreach (var vertical in new[] { false, true })
        {
            var lines = vertical ? image.Width : image.Height;
            var length = vertical ? image.Height : image.Width;
            var hits = new Dictionary<(BarcodeType, string), Hit>();
            var scanned = 0;
            foreach (var line in LinePositions(lines, tryHarder))
            {
                scanned++;
                var runs = RunsOf(image, line, vertical, length, out var count, out var positions);
                ScanLine(runs, count, positions, line, decoders, options, hits, reversed: false, length);
                Array.Reverse(runs, 0, count);
                Array.Reverse(positions, 0, count + 1);
                ScanLine(runs, count, positions, line, decoders, options, hits, reversed: true, length);
            }

            var needed = Math.Min(2, scanned);
            foreach (var hit in hits.Values.Where(h => h.Lines >= needed).OrderByDescending(h => h.Lines))
            {
                results.Add(hit.ToResult(vertical));
            }
        }

        return results;
    }

    /// <summary>Lines from the middle outwards: about 30 of them, or every line when trying harder.</summary>
    private static IEnumerable<int> LinePositions(int lines, bool tryHarder)
    {
        var step = tryHarder ? 1 : Math.Max(1, lines / 30);
        var middle = lines / 2;
        yield return middle;
        for (var offset = step; offset <= lines / 2 + step; offset += step)
        {
            if (middle - offset >= 0) yield return middle - offset;
            if (middle + offset < lines) yield return middle + offset;
        }
    }

    /// <summary>
    /// Run lengths along one line, always starting and ending with a light run (possibly of
    /// length zero). <paramref name="positions"/>[i] is where run i starts; the extra last entry is the line length.
    /// </summary>
    private static int[] RunsOf(BitImage image, int line, bool vertical, int length, out int count, out int[] positions)
    {
        var runs = new int[length + 3];
        positions = new int[length + 4];
        count = 0;
        var current = false; // light
        var run = 0;
        positions[0] = 0;
        for (var p = 0; p < length; p++)
        {
            var dark = vertical ? image[line, p] : image[p, line];
            if (dark == current)
            {
                run++;
                continue;
            }

            runs[count++] = run;
            positions[count] = p;
            current = dark;
            run = 1;
        }

        runs[count++] = run;
        positions[count] = length;
        if (current)
        {
            runs[count++] = 0;
            positions[count] = length;
        }

        return runs;
    }

    private static void ScanLine(int[] runs, int count, int[] positions, int line, List<ILinearDecoder> decoders, BarcodeReaderOptions options, Dictionary<(BarcodeType, string), Hit> hits, bool reversed, int length)
    {
        foreach (var decoder in decoders)
        {
            var from = 1;
            while (from < count)
            {
                var match = decoder.Decode(runs, count, from, options);
                if (match is null) break;

                // Pixel extent of the bars along the line, in forward coordinates.
                double start, end;
                if (!reversed)
                {
                    start = positions[match.FirstRun];
                    end = positions[match.EndRun];
                }
                else
                {
                    // positions were reversed with the runs, so run i spans [positions[i + 1], positions[i]).
                    start = positions[match.EndRun];
                    end = positions[match.FirstRun];
                }

                var key = (match.Type, match.Text);
                if (!hits.TryGetValue(key, out var hit)) hits[key] = hit = new Hit(match, reversed);
                hit.Add(line, start, end);
                from = match.EndRun + 1;
            }
        }
    }

    private sealed class Hit
    {
        private readonly LinearMatch _match;
        private readonly bool _reversed;
        private int _minLine = int.MaxValue, _maxLine = int.MinValue;
        private double _start = double.MaxValue, _end = double.MinValue;

        public Hit(LinearMatch match, bool reversed)
        {
            _match = match;
            _reversed = reversed;
        }

        public int Lines { get; private set; }

        public void Add(int line, double start, double end)
        {
            Lines++;
            _minLine = Math.Min(_minLine, line);
            _maxLine = Math.Max(_maxLine, line + 1);
            _start = Math.Min(_start, start);
            _end = Math.Max(_end, end);
        }

        public BarcodeResult ToResult(bool vertical)
        {
            // Corners clockwise from the symbol's own top-left: for a code read backwards that is the far end.
            var corners = new List<(double Along, double Across)>
            {
                (_start, _minLine), (_end, _minLine), (_end, _maxLine), (_start, _maxLine),
            };
            if (_reversed) corners = new List<(double, double)> { corners[2], corners[3], corners[0], corners[1] };
            if (vertical)
            {
                // Swapping the axes mirrors the order; this restores clockwise order in the image.
                corners = new List<(double, double)> { corners[3], corners[2], corners[1], corners[0] };
            }

            var points = corners
                .Select(c => vertical ? new BarcodePoint((float)c.Across, (float)c.Along) : new BarcodePoint((float)c.Along, (float)c.Across))
                .ToList();
            var bytes = System.Text.Encoding.UTF8.GetBytes(_match.Text);
            if (_match.Text.Any(ch => ch > 127 && ch < 256)) bytes = _match.Text.Select(ch => (byte)ch).ToArray();
            return new BarcodeResult(_match.Type, _match.Text, bytes, _match.SymbologyIdentifier, points) { IsGs1 = _match.IsGs1 };
        }
    }
}
