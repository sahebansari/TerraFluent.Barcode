namespace TerraFluent.Barcode.Reader.Imaging;

/// <summary>
/// Reads a JPEG file (ITU-T T.81: baseline, extended and progressive Huffman coding,
/// 8-bit samples, any chroma subsampling, restart intervals) into luminance. YCbCr
/// files only need their Y component, so chroma is skipped; RGB, CMYK and YCCK files
/// (Adobe) are converted in full.
/// </summary>
internal static class JpegDecoder
{
    private static readonly int[] ZigZag =
    {
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, // guards for corrupt run lengths
    };

    private static readonly float[] Cosines = BuildCosines();

    public static bool IsJpeg(byte[] data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    public static BarcodeImage Decode(byte[] data, long maxPixels, string paramName)
    {
        try
        {
            return new Decoder(data, maxPixels, paramName).Run();
        }
        catch (IndexOutOfRangeException ex)
        {
            throw new ArgumentException("The JPEG file is truncated or corrupt.", paramName, ex);
        }
    }

    private sealed class Component
    {
        public int Id;
        public int H;
        public int V;
        public int QuantTable;
        public int BlocksPerLine;
        public int BlocksPerColumn;
        public short[]? Coefficients; // null for components that are not needed
        public int DcPredictor;
        public HuffmanTable? Dc;
        public HuffmanTable? Ac;
        public int Width;  // samples
        public int Height;
    }

    private sealed class HuffmanTable
    {
        // Fast lookup of codes up to 9 bits: (length << 8) | symbol, or 0 if longer.
        public readonly ushort[] Fast = new ushort[512];
        public readonly int[] MaxCode = new int[18];
        public readonly int[] ValueOffset = new int[17];
        public readonly byte[] Symbols;

        public HuffmanTable(byte[] counts, byte[] symbols)
        {
            Symbols = symbols;
            int code = 0, k = 0;
            for (var length = 1; length <= 16; length++)
            {
                ValueOffset[length] = k - code;
                for (var i = 0; i < counts[length - 1]; i++, k++, code++)
                {
                    if (length <= 9)
                    {
                        var shift = 9 - length;
                        for (var fill = 0; fill < 1 << shift; fill++) Fast[(code << shift) | fill] = (ushort)((length << 8) | symbols[k]);
                    }
                }

                MaxCode[length] = counts[length - 1] == 0 ? -1 : code - 1;
                code <<= 1;
            }

            MaxCode[17] = int.MaxValue;
        }
    }

    private sealed class Decoder
    {
        private readonly byte[] _data;
        private readonly long _maxPixels;
        private readonly string _paramName;
        private readonly int[][] _quant = new int[4][];
        private readonly HuffmanTable?[] _dcTables = new HuffmanTable?[4];
        private readonly HuffmanTable?[] _acTables = new HuffmanTable?[4];
        private Component[] _components = Array.Empty<Component>();
        private int _width, _height, _hMax, _vMax, _mcusPerLine, _mcusPerColumn;
        private bool _progressive;
        private int _restartInterval;
        private int _adobeTransform = -1;
        private bool _frameSeen;

        // Entropy decoder state.
        private int _pos;
        private uint _bits;
        private int _bitCount;
        private int _eobRun;

        public Decoder(byte[] data, long maxPixels, string paramName)
        {
            _data = data;
            _maxPixels = maxPixels;
            _paramName = paramName;
        }

        public BarcodeImage Run()
        {
            _pos = 2;
            while (true)
            {
                var marker = NextMarker();
                if (marker == 0xD9) break; // EOI
                if (marker is >= 0xD0 and <= 0xD7 or 0x01) continue; // stray RST or TEM: no length

                var length = (_data[_pos] << 8) | _data[_pos + 1];
                var segment = _pos + 2;
                var end = _pos + length;
                if (length < 2 || end > _data.Length) throw Corrupt("truncated");

                switch (marker)
                {
                    case 0xDB: ReadQuantTables(segment, end); break;
                    case 0xC4: ReadHuffmanTables(segment, end); break;
                    case 0xDD: _restartInterval = (_data[segment] << 8) | _data[segment + 1]; break;
                    case 0xEE: ReadAdobe(segment, end); break;
                    case 0xC0:
                    case 0xC1:
                    case 0xC2:
                        ReadFrame(segment, marker == 0xC2);
                        break;
                    case 0xC3:
                    case >= 0xC5 and <= 0xC7:
                    case >= 0xC9 and <= 0xCB:
                    case >= 0xCD and <= 0xCF:
                        throw new NotSupportedException("Lossless, hierarchical and arithmetic-coded JPEG files are not supported; save the image as a baseline or progressive JPEG, or decode it yourself and use BarcodeImage.FromPixels.");
                    case 0xDA:
                        _pos = end;
                        ReadScan(segment);
                        continue; // _pos now points past the entropy-coded data
                }

                _pos = end;
            }

            if (!_frameSeen) throw Corrupt("has no frame header");
            return Output();
        }

        private ArgumentException Corrupt(string what) => new($"The JPEG file {what}.", _paramName);

        /// <summary>Skips to the next marker and returns its code, leaving _pos after it.</summary>
        private int NextMarker()
        {
            while (_pos + 1 < _data.Length)
            {
                if (_data[_pos] == 0xFF && _data[_pos + 1] != 0x00 && _data[_pos + 1] != 0xFF)
                {
                    var marker = _data[_pos + 1];
                    _pos += 2;
                    return marker;
                }

                _pos++;
            }

            return 0xD9; // treat a missing EOI as the end
        }

        private void ReadQuantTables(int p, int end)
        {
            while (p < end)
            {
                var precision = _data[p] >> 4;
                var id = _data[p] & 3;
                p++;
                var table = new int[64];
                for (var i = 0; i < 64; i++)
                {
                    table[ZigZag[i]] = precision == 0 ? _data[p++] : (_data[p++] << 8) | _data[p++];
                }

                _quant[id] = table;
            }
        }

        private void ReadHuffmanTables(int p, int end)
        {
            while (p < end)
            {
                var cls = _data[p] >> 4;
                var id = _data[p] & 3;
                p++;
                var counts = new byte[16];
                Buffer.BlockCopy(_data, p, counts, 0, 16);
                p += 16;
                var total = counts.Sum(c => c);
                var symbols = new byte[total];
                Buffer.BlockCopy(_data, p, symbols, 0, total);
                p += total;
                var table = new HuffmanTable(counts, symbols);
                if (cls == 0) _dcTables[id] = table;
                else _acTables[id] = table;
            }
        }

        private void ReadAdobe(int p, int end)
        {
            if (end - p >= 12 && _data[p] == 'A' && _data[p + 1] == 'd' && _data[p + 2] == 'o' && _data[p + 3] == 'b' && _data[p + 4] == 'e')
            {
                _adobeTransform = _data[p + 11];
            }
        }

        private void ReadFrame(int p, bool progressive)
        {
            if (_frameSeen) throw Corrupt("has more than one frame");
            _frameSeen = true;
            _progressive = progressive;
            if (_data[p] != 8) throw new NotSupportedException("Only 8-bit JPEG files are supported.");
            _height = (_data[p + 1] << 8) | _data[p + 2];
            _width = (_data[p + 3] << 8) | _data[p + 4];
            var count = _data[p + 5];
            if (_width == 0 || _height == 0 || count is not (1 or 3 or 4)) throw Corrupt("header is invalid or unsupported");
            BarcodeImage.CheckSize(_width, _height, _maxPixels, _paramName);

            _components = new Component[count];
            for (var i = 0; i < count; i++)
            {
                var o = p + 6 + i * 3;
                _components[i] = new Component { Id = _data[o], H = Math.Max(1, _data[o + 1] >> 4), V = Math.Max(1, _data[o + 1] & 15), QuantTable = _data[o + 2] & 3 };
            }

            _hMax = _components.Max(c => c.H);
            _vMax = _components.Max(c => c.V);
            _mcusPerLine = (_width + 8 * _hMax - 1) / (8 * _hMax);
            _mcusPerColumn = (_height + 8 * _vMax - 1) / (8 * _vMax);
            var needAll = !IsYcc();
            for (var i = 0; i < count; i++)
            {
                var c = _components[i];
                c.Width = (_width * c.H + _hMax - 1) / _hMax;
                c.Height = (_height * c.V + _vMax - 1) / _vMax;
                c.BlocksPerLine = _mcusPerLine * c.H;
                c.BlocksPerColumn = _mcusPerColumn * c.V;
                if (needAll || i == 0) c.Coefficients = new short[c.BlocksPerLine * c.BlocksPerColumn * 64];
            }
        }

        /// <summary>Whether the first component is luminance (greyscale, or YCbCr as JFIF and most files use).</summary>
        private bool IsYcc()
        {
            if (_components.Length == 1) return true;
            if (_components.Length == 4) return false;
            if (_adobeTransform == 0) return false;
            if (_adobeTransform < 0 && _components[0].Id == 'R' && _components[1].Id == 'G' && _components[2].Id == 'B') return false;
            return true;
        }

        private void ReadScan(int p)
        {
            if (!_frameSeen) throw Corrupt("has a scan before its frame header");
            var count = _data[p++];
            var scan = new Component[count];
            for (var i = 0; i < count; i++)
            {
                var id = _data[p++];
                var tables = _data[p++];
                var c = _components.FirstOrDefault(x => x.Id == id) ?? throw Corrupt("scan names an unknown component");
                c.Dc = _dcTables[tables >> 4];
                c.Ac = _acTables[tables & 3];
                scan[i] = c;
            }

            int ss = _data[p], se = _data[p + 1], ah = _data[p + 2] >> 4, al = _data[p + 2] & 15;
            if (!_progressive)
            {
                ss = 0;
                se = 63;
                ah = al = 0;
            }

            if (se > 63 || ss > se) throw Corrupt("scan header is invalid");

            _bits = 0;
            _bitCount = 0;
            _eobRun = 0;
            foreach (var c in scan) c.DcPredictor = 0;

            int total;
            if (count == 1 && scan[0].Coefficients is null)
            {
                // A scan of a component that is not needed (chroma): skip to the next marker.
            }
            else if (count == 1)
            {
                var c = scan[0];
                int w = (c.Width + 7) / 8, h = (c.Height + 7) / 8;
                total = w * h;
                for (var n = 0; n < total; n++)
                {
                    Restart(n);
                    DecodeBlock(c, n / w, n % w, ss, se, ah, al);
                }
            }
            else
            {
                total = _mcusPerLine * _mcusPerColumn;
                for (var n = 0; n < total; n++)
                {
                    Restart(n);
                    int mcuRow = n / _mcusPerLine, mcuCol = n % _mcusPerLine;
                    foreach (var c in scan)
                    {
                        for (var v = 0; v < c.V; v++)
                        {
                            for (var h = 0; h < c.H; h++) DecodeBlock(c, mcuRow * c.V + v, mcuCol * c.H + h, ss, se, ah, al);
                        }
                    }
                }
            }

            // Leave _pos at the next marker that is not a restart marker.
            while (_pos + 1 < _data.Length && !(_data[_pos] == 0xFF && _data[_pos + 1] != 0 && (_data[_pos + 1] < 0xD0 || _data[_pos + 1] > 0xD7) && _data[_pos + 1] != 0xFF))
            {
                _pos++;
            }

            void Restart(int n)
            {
                if (_restartInterval == 0 || n == 0 || n % _restartInterval != 0) return;
                _bits = 0;
                _bitCount = 0;
                _eobRun = 0;
                foreach (var c in scan) c.DcPredictor = 0;
                while (_pos + 1 < _data.Length)
                {
                    if (_data[_pos] == 0xFF && _data[_pos + 1] >= 0xD0 && _data[_pos + 1] <= 0xD7)
                    {
                        _pos += 2;
                        return;
                    }

                    _pos++;
                }
            }
        }

        private void DecodeBlock(Component c, int row, int col, int ss, int se, int ah, int al)
        {
            if (row >= c.BlocksPerColumn || col >= c.BlocksPerLine) return;
            var coef = c.Coefficients;
            var o = (row * c.BlocksPerLine + col) * 64;
            if (!_progressive)
            {
                DecodeBaseline(c, coef, o);
            }
            else if (ss == 0)
            {
                // DC scans (spectral selection always starts a DC scan on its own).
                if (ah == 0)
                {
                    var t = DecodeHuffman(c.Dc);
                    var diff = t == 0 ? 0 : Extend(ReceiveBits(t), t);
                    c.DcPredictor += diff;
                    if (coef is not null) coef[o] = (short)(c.DcPredictor << al);
                }
                else if (ReadBit() != 0 && coef is not null)
                {
                    coef[o] |= (short)(1 << al);
                }
            }
            else if (ah == 0)
            {
                DecodeAcFirst(c, coef, o, ss, se, al);
            }
            else
            {
                DecodeAcRefine(c, coef, o, ss, se, al);
            }
        }

        private void DecodeBaseline(Component c, short[]? coef, int o)
        {
            var t = DecodeHuffman(c.Dc);
            var diff = t == 0 ? 0 : Extend(ReceiveBits(t), t);
            c.DcPredictor += diff;
            if (coef is not null) coef[o] = (short)c.DcPredictor;
            for (var k = 1; k < 64;)
            {
                var rs = DecodeHuffman(c.Ac);
                int s = rs & 15, r = rs >> 4;
                if (s == 0)
                {
                    if (r != 15) break;
                    k += 16;
                    continue;
                }

                k += r;
                var value = Extend(ReceiveBits(s), s);
                if (coef is not null && k < 64) coef[o + ZigZag[k]] = (short)value;
                k++;
            }
        }

        private void DecodeAcFirst(Component c, short[]? coef, int o, int ss, int se, int al)
        {
            if (_eobRun > 0)
            {
                _eobRun--;
                return;
            }

            for (var k = ss; k <= se;)
            {
                var rs = DecodeHuffman(c.Ac);
                int s = rs & 15, r = rs >> 4;
                if (s == 0)
                {
                    if (r < 15)
                    {
                        _eobRun = (1 << r) - 1;
                        if (r > 0) _eobRun += ReceiveBits(r);
                        break;
                    }

                    k += 16;
                    continue;
                }

                k += r;
                var value = Extend(ReceiveBits(s), s) * (1 << al);
                if (coef is not null && k < 64) coef[o + ZigZag[k]] = (short)value;
                k++;
            }
        }

        private void DecodeAcRefine(Component c, short[]? coef, int o, int ss, int se, int al)
        {
            var p1 = 1 << al;
            var m1 = -1 << al;
            var k = ss;
            short Get(int index) => coef is null ? (short)0 : coef[o + ZigZag[index]];
            void Refine(int index)
            {
                if (ReadBit() == 0 || coef is null) return;
                var z = o + ZigZag[index];
                if ((coef[z] & p1) == 0) coef[z] = (short)(coef[z] + (coef[z] >= 0 ? p1 : m1));
            }

            if (_eobRun == 0)
            {
                for (; k <= se; k++)
                {
                    var rs = DecodeHuffman(c.Ac);
                    int r = rs >> 4, s = rs & 15;
                    var value = 0;
                    if (s != 0)
                    {
                        value = ReadBit() != 0 ? p1 : m1;
                    }
                    else if (r != 15)
                    {
                        _eobRun = 1 << r;
                        if (r > 0) _eobRun += ReceiveBits(r);
                        break;
                    }

                    while (k <= se)
                    {
                        if (Get(k) != 0)
                        {
                            Refine(k);
                        }
                        else
                        {
                            if (--r < 0) break;
                        }

                        k++;
                    }

                    if (value != 0 && k <= se && coef is not null) coef[o + ZigZag[k]] = (short)value;
                }
            }

            if (_eobRun > 0)
            {
                for (; k <= se; k++)
                {
                    if (Get(k) != 0) Refine(k);
                }

                _eobRun--;
            }
        }

        private int DecodeHuffman(HuffmanTable? table)
        {
            if (table is null) throw Corrupt("uses an undefined Huffman table");
            Fill(16);
            var peek = (int)(_bits >> (_bitCount - 9)) & 0x1FF;
            var fast = table.Fast[peek];
            if (fast != 0)
            {
                _bitCount -= fast >> 8;
                return fast & 0xFF;
            }

            var code = 0;
            for (var length = 1; length <= 16; length++)
            {
                code = (code << 1) | ReadBit();
                if (code <= table.MaxCode[length])
                {
                    return table.Symbols[table.ValueOffset[length] + code];
                }
            }

            throw Corrupt("has an invalid Huffman code");
        }

        private int ReceiveBits(int n)
        {
            if (n == 0) return 0;
            Fill(n);
            _bitCount -= n;
            return (int)(_bits >> _bitCount) & ((1 << n) - 1);
        }

        private int ReadBit()
        {
            Fill(1);
            _bitCount--;
            return (int)(_bits >> _bitCount) & 1;
        }

        private static int Extend(int value, int bits) => value < 1 << (bits - 1) ? value - (1 << bits) + 1 : value;

        /// <summary>Makes sure at least <paramref name="n"/> bits are buffered; past a marker or the end, zeros are fed.</summary>
        private void Fill(int n)
        {
            while (_bitCount < n || _bitCount < 9)
            {
                int b;
                if (_pos >= _data.Length)
                {
                    b = 0;
                }
                else if (_data[_pos] == 0xFF)
                {
                    var next = _pos + 1 < _data.Length ? _data[_pos + 1] : 0xD9;
                    if (next == 0x00)
                    {
                        b = 0xFF;
                        _pos += 2;
                    }
                    else
                    {
                        b = 0; // a marker: do not consume it
                    }
                }
                else
                {
                    b = _data[_pos++];
                }

                _bits = (_bits << 8) | (uint)b;
                _bitCount += 8;
                if (_bitCount > 24) break;
            }
        }

        private BarcodeImage Output()
        {
            var planes = new byte[_components.Length][];
            for (var i = 0; i < _components.Length; i++)
            {
                var c = _components[i];
                if (c.Coefficients is null) continue;
                var q = _quant[c.QuantTable] ?? throw Corrupt("uses an undefined quantisation table");
                planes[i] = Idct(c, q);
            }

            var lum = new byte[(long)_width * _height];
            var ycc = IsYcc();
            for (var y = 0; y < _height; y++)
            {
                for (var x = 0; x < _width; x++)
                {
                    int Sample(int i)
                    {
                        var c = _components[i];
                        var sx = x * c.H / _hMax;
                        var sy = y * c.V / _vMax;
                        return planes[i][sy * c.BlocksPerLine * 8 + sx];
                    }

                    byte value;
                    if (ycc)
                    {
                        value = (byte)Sample(0);
                    }
                    else if (_components.Length == 3)
                    {
                        value = BarcodeImage.Composite(Sample(0), Sample(1), Sample(2), 255);
                    }
                    else
                    {
                        int c0 = Sample(0), c1 = Sample(1), c2 = Sample(2), k = Sample(3);
                        if (_adobeTransform == 2)
                        {
                            // YCCK: the first three are YCbCr-coded inverted CMY.
                            var (r, g, b) = YccToRgb(c0, c1, c2);
                            c0 = r;
                            c1 = g;
                            c2 = b;
                        }

                        // Adobe stores CMYK inverted (255 = no ink).
                        value = BarcodeImage.Composite(c0 * k / 255, c1 * k / 255, c2 * k / 255, 255);
                    }

                    lum[(long)y * _width + x] = value;
                }
            }

            return new BarcodeImage(_width, _height, lum);
        }

        private static (int R, int G, int B) YccToRgb(int y, int cb, int cr)
        {
            static int Clamp(double v) => v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5);
            return (Clamp(y + 1.402 * (cr - 128)), Clamp(y - 0.344136 * (cb - 128) - 0.714136 * (cr - 128)), Clamp(y + 1.772 * (cb - 128)));
        }

        private static byte[] Idct(Component c, int[] quant)
        {
            var stride = c.BlocksPerLine * 8;
            var plane = new byte[stride * c.BlocksPerColumn * 8];
            var block = new float[64];
            var temp = new float[64];
            var coef = c.Coefficients!;
            for (var by = 0; by < c.BlocksPerColumn; by++)
            {
                for (var bx = 0; bx < c.BlocksPerLine; bx++)
                {
                    var o = (by * c.BlocksPerLine + bx) * 64;
                    for (var i = 0; i < 64; i++) block[i] = coef[o + i] * quant[i];

                    // Rows: temp[v, x] = sum_u block[v, u] * cos(x, u).
                    for (var v = 0; v < 8; v++)
                    {
                        for (var x = 0; x < 8; x++)
                        {
                            float sum = 0;
                            for (var u = 0; u < 8; u++) sum += block[v * 8 + u] * Cosines[x * 8 + u];
                            temp[v * 8 + x] = sum;
                        }
                    }

                    // Columns.
                    for (var y = 0; y < 8; y++)
                    {
                        for (var x = 0; x < 8; x++)
                        {
                            float sum = 0;
                            for (var v = 0; v < 8; v++) sum += temp[v * 8 + x] * Cosines[y * 8 + v];
                            var value = (int)Math.Round(sum + 128);
                            plane[(by * 8 + y) * stride + bx * 8 + x] = (byte)(value < 0 ? 0 : value > 255 ? 255 : value);
                        }
                    }
                }
            }

            return plane;
        }
    }

    /// <summary>cos((2x + 1) u pi / 16) * C(u) / 2, indexed [x * 8 + u].</summary>
    private static float[] BuildCosines()
    {
        var table = new float[64];
        for (var x = 0; x < 8; x++)
        {
            for (var u = 0; u < 8; u++)
            {
                var cu = u == 0 ? 1 / Math.Sqrt(2) : 1.0;
                table[x * 8 + u] = (float)(cu * Math.Cos((2 * x + 1) * u * Math.PI / 16) / 2);
            }
        }

        return table;
    }
}
