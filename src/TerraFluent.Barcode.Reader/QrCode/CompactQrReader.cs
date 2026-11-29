using TerraFluent.Barcode.Reader.Common;
using TerraFluent.Barcode.Reader.Imaging;
using Point = TerraFluent.Barcode.Reader.Common.Geometry.Point;

namespace TerraFluent.Barcode.Reader.QrCode;

/// <summary>
/// Finds Micro QR and rMQR symbols from a single finder pattern, at any rotation, mirrored or
/// not. The light ring inside the finder gives its corners; each of the eight ways the symbol
/// could lie is tried against the timing pattern and the format information beside the
/// finder. The grid is then followed outwards along the timing patterns on the symbol's edges
/// (Micro QR: the top row and left column; rMQR: all four edges), each dark timing module
/// adding a point to a least-squares fit of the grid, so that a long rMQR symbol is mapped
/// to its far end.
/// </summary>
internal static class CompactQrReader
{
    private const int MaxCandidates = 24;

    public static List<BarcodeResult> Read(BitImage image, IReadOnlyList<FinderPatternFinder.Candidate> finders, BarcodeReaderOptions options, bool all, IReadOnlyList<BarcodeResult> found)
    {
        var results = new List<BarcodeResult>();
        bool micro = options.Allows(BarcodeType.MicroQrCode), rmqr = options.Allows(BarcodeType.RectangularMicroQrCode);
        if (!micro && !rmqr) return results;

        foreach (var c in finders.OrderByDescending(c => c.Count).Take(MaxCandidates))
        {
            var centre = new Point(c.X, c.Y);
            if (results.Concat(found).Any(r => Inside(r.Corners, centre))) continue;
            var result = TryFinder(image, centre, c.ModuleSize, micro, rmqr);
            if (result is null) continue;
            results.Add(result);
            if (!all) break;
        }

        return results;
    }

    private static bool Inside(IReadOnlyList<BarcodePoint> polygon, Point p)
    {
        if (polygon.Count < 3) return false;
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }

        return inside;
    }

    private static BarcodeResult? TryFinder(BitImage image, Point centre, double module, bool micro, bool rmqr)
    {
        // Seed the light ring: walk right from the centre, through the dark 3x3 centre square.
        Point? seed = null;
        for (var t = 0.0; t < module * 3; t += 0.5)
        {
            var p = centre + new Point(t, 0);
            if (image.Sample(p.X, p.Y) == false)
            {
                seed = p;
                break;
            }
        }

        if (seed is null) return null;
        var corners = Rings.LightRingCorners(image, seed.Value, centre, 2);
        if (corners is null) return null;

        // The ring's outer edge runs from module 1 to module 6 on both axes.
        var ring = new[] { new Point(1, 1), new Point(6, 1), new Point(6, 6), new Point(1, 6) };
        for (var turns = 0; turns < 4; turns++)
        {
            foreach (var mirrored in new[] { false, true })
            {
                var fit = new GridFit(image);
                for (var i = 0; i < 4; i++)
                {
                    var corner = corners[(turns + (mirrored ? 4 - i : i)) % 4];
                    fit.Add(ring[i], corner);
                }

                if (!fit.Refit(perspective: false)) continue;

                // Timing along the top row: light separator at 7, then dark at the even columns.
                if (fit.Dark(7.5, 0.5) || !fit.Dark(8.5, 0.5) || fit.Dark(9.5, 0.5)) continue;
                fit.Track(8, 0, 0, -1);
                fit.Track(10, 0, 0, -1);

                if (micro)
                {
                    var result = TryMicro(image, fit.Clone());
                    if (result is not null) return result;
                }

                if (rmqr)
                {
                    var result = TryRmqr(image, fit.Clone());
                    if (result is not null) return result;
                }
            }
        }

        return null;
    }

    private static BarcodeResult? TryMicro(BitImage image, GridFit fit)
    {
        var bits = 0;
        for (var i = 0; i < 8; i++) if (fit.Dark(8.5, i + 1.5)) bits |= 1 << i;
        for (var i = 8; i < 15; i++) if (fit.Dark(15 - i + 0.5, 8.5)) bits |= 1 << i;
        var format = CompactQrDecoder.MicroFormat(bits);
        if (format is null) return null;
        var (number, mask) = format.Value;
        var size = CompactQrDecoder.MicroSize(number);

        for (var x = 12; x < size; x += 2) fit.Track(x, 0, 0, -1);
        for (var y = 8; y < size; y += 2) fit.Track(0, y, -1, 0);
        fit.Refit(perspective: false);

        var grid = fit.Sample(size, size);
        if (grid is null) return null;
        var decoded = CompactQrDecoder.DecodeMicro(grid, number, mask);
        if (decoded is null) return null;
        return Result(BarcodeType.MicroQrCode, decoded, fit, size, size, (size - 9) / 2);
    }

    private static BarcodeResult? TryRmqr(BitImage image, GridFit fit)
    {
        var bits = 0;
        for (var n = 0; n < 18; n++) if (fit.Dark(8 + n / 5 + 0.5, 1 + n % 5 + 0.5)) bits |= 1 << n;
        var format = CompactQrDecoder.RmqrFormat(bits, subFinderCopy: false);
        if (format is null) return null;
        var (index, high) = format.Value;
        var info = CompactQrDecoder.RmqrVersions[index];
        int w = info.Width, h = info.Height;

        // Out along the top row, down the left column, back along the bottom row and up the right column.
        if (!fit.TrackRun(12, w - 1, 2, x => (x, 0), 0, -1)) return null;
        if (h > 9) fit.TrackRun(8, h - 1, 2, y => (0, y), -1, 0);
        if (!fit.TrackRun(0, w - 1, 2, x => (x, h - 1), 0, 1)) return null;
        fit.TrackRun(0, h - 1, 2, y => (w - 1, y), 1, 0);
        if (!fit.Refit(perspective: true)) fit.Refit(perspective: false);

        // Both copies of the format information must agree with the grid.
        var right = 0;
        for (var n = 0; n < 18; n++)
        {
            var (mx, my) = n < 15 ? (w - 8 + n / 5, h - 6 + n % 5) : (w - 5 + n - 15, h - 6);
            if (fit.Dark(mx + 0.5, my + 0.5)) right |= 1 << n;
        }

        if (CompactQrDecoder.RmqrFormat(right, subFinderCopy: true) is { } other && other != format.Value) return null;

        var grid = fit.Sample(w, h);
        if (grid is null) return null;
        var decoded = CompactQrDecoder.DecodeRmqr(grid, index, high);
        if (decoded is null) return null;
        return Result(BarcodeType.RectangularMicroQrCode, decoded, fit, w, h, null);
    }

    private static BarcodeResult Result(BarcodeType type, CompactQrDecoder.Decoded decoded, GridFit fit, int w, int h, int? version)
    {
        var corners = new[] { (0.0, 0.0), (w, 0.0), (w, h), (0.0, h) }
            .Select(c => fit.ToImage(c.Item1, c.Item2))
            .Select(p => new BarcodePoint((float)p.X, (float)p.Y))
            .ToList();
        var parsed = decoded.Parsed;
        return new BarcodeResult(type, parsed.Text, parsed.Bytes, parsed.SymbologyIdentifier, corners)
        {
            IsGs1 = parsed.IsGs1,
            QrVersion = version,
            QrErrorCorrection = decoded.Level,
            ErrorsCorrected = decoded.ErrorsCorrected,
        };
    }

    /// <summary>
    /// Pairs of module and image points, and the transform fitted to them. Each tracked timing
    /// module adds the midpoint of its outer edge.
    /// </summary>
    private sealed class GridFit
    {
        private readonly BitImage _image;
        private readonly List<Point> _modules;
        private readonly List<Point> _points;
        private PerspectiveTransform? _transform;

        public GridFit(BitImage image)
            : this(image, new List<Point>(), new List<Point>(), null)
        {
        }

        private GridFit(BitImage image, List<Point> modules, List<Point> points, PerspectiveTransform? transform)
        {
            _image = image;
            _modules = modules;
            _points = points;
            _transform = transform;
        }

        public GridFit Clone() => new(_image, new List<Point>(_modules), new List<Point>(_points), _transform);

        public void Add(Point module, Point image)
        {
            _modules.Add(module);
            _points.Add(image);
        }

        public bool Refit(bool perspective)
        {
            var t = perspective ? PerspectiveTransform.FitHomography(_modules, _points) : PerspectiveTransform.FitAffine(_modules, _points);
            if (t is null) return false;
            _transform = t;
            return true;
        }

        public Point ToImage(double x, double y)
        {
            var (ix, iy) = _transform!.Transform(x, y);
            return new Point(ix, iy);
        }

        public bool Dark(double x, double y)
        {
            var p = ToImage(x, y);
            return _image.Sample(p.X, p.Y) ?? false;
        }

        /// <summary>Tracks every <paramref name="step"/>th module from <paramref name="from"/> to <paramref name="to"/>; false if several in a row are lost.</summary>
        public bool TrackRun(int from, int to, int step, Func<int, (int X, int Y)> module, int nx, int ny)
        {
            var missed = 0;
            for (var i = from; i <= to; i += step)
            {
                var (x, y) = module(i);
                if (Track(x, y, nx, ny))
                {
                    missed = 0;
                }
                else if (++missed >= 3)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Finds the dark edge module (<paramref name="x"/>, <paramref name="y"/>) near where the fit puts
        /// it: its outer edge along the outward normal (<paramref name="nx"/>, <paramref name="ny"/>), and
        /// its centre along the edge when its neighbours there are light. Adds the point and refits.
        /// </summary>
        public bool Track(int x, int y, int nx, int ny)
        {
            var centre = ToImage(x + 0.5, y + 0.5);
            if (!DarkAt(centre)) return false;
            var outward = ToImage(x + 0.5 + nx, y + 0.5 + ny) - centre;
            var along = ToImage(x + 0.5 + ny, y + 0.5 - nx) - centre; // perpendicular to the normal, within the edge
            double outLength = outward.Length, alongLength = along.Length;
            if (outLength < 0.5 || alongLength < 0.5) return false;
            var n = outward * (1 / outLength);
            var a = along * (1 / alongLength);

            var edge = Walk(centre, n, outLength * 1.5);
            if (edge is null) return false;
            var point = centre + n * edge.Value;

            var forward = Walk(centre, a, alongLength * 1.2);
            var back = Walk(centre, a * -1, alongLength * 1.2);
            if (forward is double f && back is double b && f + b > alongLength * 0.5) point += a * ((f - b) / 2);

            Add(new Point(x + 0.5 + nx * 0.5, y + 0.5 + ny * 0.5), point);
            Refit(perspective: false);
            return true;
        }

        /// <summary>The distance from <paramref name="start"/> along <paramref name="direction"/> to the first light sample, or <c>null</c> beyond <paramref name="limit"/>.</summary>
        private double? Walk(Point start, Point direction, double limit)
        {
            const double Step = 0.25;
            for (var s = Step; s <= limit; s += Step)
            {
                if (!DarkAt(start + direction * s)) return s - Step / 2;
            }

            return null;
        }

        private bool DarkAt(Point p) => _image.Sample(p.X, p.Y) ?? false;

        public bool[]? Sample(int width, int height)
        {
            var grid = new bool[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var p = ToImage(x + 0.5, y + 0.5);
                    if (double.IsNaN(p.X) || double.IsNaN(p.Y) || p.X < -1 || p.Y < -1 || p.X > _image.Width + 1 || p.Y > _image.Height + 1) return null;
                    grid[y * width + x] = DarkAt(p);
                }
            }

            return grid;
        }
    }
}
