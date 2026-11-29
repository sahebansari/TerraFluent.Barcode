using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.DataMatrix;

/// <summary>
/// Turns a sampled Data Matrix module grid into data codewords: strips the finder and
/// timing edges of each data region, reads the codeword bits in the diagonal "utah"
/// placement of ISO/IEC 16022 Annex F, de-interleaves the blocks and corrects errors.
/// </summary>
internal static class DataMatrixGridDecoder
{
    public static (byte[] Data, int Corrected)? Decode(bool[] grid, DataMatrixSymbol symbol)
    {
        int regionH = symbol.RegionHeight, regionW = symbol.RegionWidth;
        int numRows = regionH * symbol.RegionRows, numCols = regionW * symbol.RegionCols;
        var mapping = new bool[numRows * numCols];
        for (var y = 0; y < numRows; y++)
        {
            var matrixY = y / regionH * (regionH + 2) + y % regionH + 1;
            for (var x = 0; x < numCols; x++)
            {
                var matrixX = x / regionW * (regionW + 2) + x % regionW + 1;
                mapping[y * numCols + x] = grid[matrixY * symbol.Cols + matrixX];
            }
        }

        var total = symbol.DataCodewords + symbol.EccCodewords;
        var codewords = new int[total];
        new Placement(mapping, numRows, numCols, codewords).Run();

        var blocks = symbol.Blocks;
        var eccPerBlock = symbol.EccCodewords / blocks;
        var data = new byte[symbol.DataCodewords];
        var corrected = 0;
        for (var b = 0; b < blocks; b++)
        {
            var count = (symbol.DataCodewords - b + blocks - 1) / blocks;
            var block = new int[count + eccPerBlock];
            for (var i = 0; i < count; i++) block[i] = codewords[b + i * blocks];
            for (var j = 0; j < eccPerBlock; j++) block[count + j] = codewords[symbol.DataCodewords + b + j * blocks];
            var fixedCount = ReedSolomonDecoder.Decode(GaloisField.DataMatrix, block, eccPerBlock);
            if (fixedCount < 0) return null;
            corrected += fixedCount;
            for (var i = 0; i < count; i++) data[b + i * blocks] = (byte)block[i];
        }

        return (data, corrected);
    }

    /// <summary>The Annex F placement walk, reading bits instead of writing them.</summary>
    private sealed class Placement
    {
        private readonly bool[] _mapping;
        private readonly bool[] _visited;
        private readonly int _rows;
        private readonly int _cols;
        private readonly int[] _codewords;

        public Placement(bool[] mapping, int rows, int cols, int[] codewords)
        {
            _mapping = mapping;
            _rows = rows;
            _cols = cols;
            _codewords = codewords;
            _visited = new bool[rows * cols];
        }

        public void Run()
        {
            var pos = 0;
            int row = 4, col = 0;
            do
            {
                if (row == _rows && col == 0) Corner1(pos++);
                if (row == _rows - 2 && col == 0 && _cols % 4 != 0) Corner2(pos++);
                if (row == _rows - 2 && col == 0 && _cols % 8 == 4) Corner3(pos++);
                if (row == _rows + 4 && col == 2 && _cols % 8 == 0) Corner4(pos++);

                do
                {
                    if (row < _rows && col >= 0 && !_visited[row * _cols + col]) Utah(row, col, pos++);
                    row -= 2;
                    col += 2;
                }
                while (row >= 0 && col < _cols);
                row++;
                col += 3;

                do
                {
                    if (row >= 0 && col < _cols && !_visited[row * _cols + col]) Utah(row, col, pos++);
                    row += 2;
                    col -= 2;
                }
                while (row < _rows && col >= 0);
                row += 3;
                col++;
            }
            while (row < _rows || col < _cols);
        }

        private void Module(int row, int col, int pos, int bit)
        {
            if (row < 0)
            {
                row += _rows;
                col += 4 - (_rows + 4) % 8;
            }

            if (col < 0)
            {
                col += _cols;
                row += 4 - (_cols + 4) % 8;
            }

            _visited[row * _cols + col] = true;
            if (pos < _codewords.Length && _mapping[row * _cols + col]) _codewords[pos] |= 1 << (8 - bit);
        }

        private void Utah(int row, int col, int pos)
        {
            Module(row - 2, col - 2, pos, 1);
            Module(row - 2, col - 1, pos, 2);
            Module(row - 1, col - 2, pos, 3);
            Module(row - 1, col - 1, pos, 4);
            Module(row - 1, col, pos, 5);
            Module(row, col - 2, pos, 6);
            Module(row, col - 1, pos, 7);
            Module(row, col, pos, 8);
        }

        private void Corner1(int pos)
        {
            Module(_rows - 1, 0, pos, 1);
            Module(_rows - 1, 1, pos, 2);
            Module(_rows - 1, 2, pos, 3);
            Module(0, _cols - 2, pos, 4);
            Module(0, _cols - 1, pos, 5);
            Module(1, _cols - 1, pos, 6);
            Module(2, _cols - 1, pos, 7);
            Module(3, _cols - 1, pos, 8);
        }

        private void Corner2(int pos)
        {
            Module(_rows - 3, 0, pos, 1);
            Module(_rows - 2, 0, pos, 2);
            Module(_rows - 1, 0, pos, 3);
            Module(0, _cols - 4, pos, 4);
            Module(0, _cols - 3, pos, 5);
            Module(0, _cols - 2, pos, 6);
            Module(0, _cols - 1, pos, 7);
            Module(1, _cols - 1, pos, 8);
        }

        private void Corner3(int pos)
        {
            Module(_rows - 3, 0, pos, 1);
            Module(_rows - 2, 0, pos, 2);
            Module(_rows - 1, 0, pos, 3);
            Module(0, _cols - 2, pos, 4);
            Module(0, _cols - 1, pos, 5);
            Module(1, _cols - 1, pos, 6);
            Module(2, _cols - 1, pos, 7);
            Module(3, _cols - 1, pos, 8);
        }

        private void Corner4(int pos)
        {
            Module(_rows - 1, 0, pos, 1);
            Module(_rows - 1, _cols - 1, pos, 2);
            Module(0, _cols - 3, pos, 3);
            Module(0, _cols - 2, pos, 4);
            Module(0, _cols - 1, pos, 5);
            Module(1, _cols - 3, pos, 6);
            Module(1, _cols - 2, pos, 7);
            Module(1, _cols - 1, pos, 8);
        }
    }
}
