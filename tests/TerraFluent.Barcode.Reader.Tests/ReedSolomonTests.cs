using TerraFluent.Barcode.Reader.Common;

namespace TerraFluent.Barcode.Reader.Tests;

public class ReedSolomonTests
{
    /// <summary>Appends check words for generator roots a^0..a^(n-1), the QR code convention.</summary>
    private static int[] Encode(int[] data, int checkWords)
    {
        var field = GaloisField.QrCode;
        var generator = new[] { 1 };
        for (var i = 0; i < checkWords; i++)
        {
            var next = new int[generator.Length + 1];
            for (var j = 0; j < generator.Length; j++)
            {
                next[j] ^= generator[j];
                next[j + 1] ^= field.Multiply(generator[j], field.Exp(i));
            }

            generator = next;
        }

        var remainder = new int[data.Length + checkWords];
        Array.Copy(data, remainder, data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            var coefficient = remainder[i];
            if (coefficient == 0) continue;
            for (var j = 1; j < generator.Length; j++) remainder[i + j] ^= field.Multiply(generator[j], coefficient);
        }

        var block = new int[data.Length + checkWords];
        Array.Copy(data, block, data.Length);
        Array.Copy(remainder, data.Length, block, data.Length, checkWords);
        return block;
    }

    [Theory]
    [InlineData(19, 7)]
    [InlineData(16, 10)]
    [InlineData(115, 30)]
    public void CorrectsUpToHalfTheCheckWords(int dataWords, int checkWords)
    {
        var random = new Random(dataWords);
        for (var trial = 0; trial < 50; trial++)
        {
            var data = Enumerable.Range(0, dataWords).Select(_ => random.Next(256)).ToArray();
            var block = Encode(data, checkWords);
            Assert.Equal(0, ReedSolomonDecoder.Decode(GaloisField.QrCode, (int[])block.Clone(), checkWords));

            var errors = random.Next(1, checkWords / 2 + 1);
            var damaged = (int[])block.Clone();
            foreach (var position in Enumerable.Range(0, block.Length).OrderBy(_ => random.Next()).Take(errors))
            {
                damaged[position] ^= random.Next(1, 256);
            }

            Assert.Equal(errors, ReedSolomonDecoder.Decode(GaloisField.QrCode, damaged, checkWords));
            Assert.Equal(block, damaged);
        }
    }

    [Fact]
    public void ReportsUncorrectableBlocks()
    {
        var random = new Random(5);
        var failures = 0;
        for (var trial = 0; trial < 50; trial++)
        {
            var block = Encode(Enumerable.Range(0, 20).Select(_ => random.Next(256)).ToArray(), 8);
            foreach (var position in Enumerable.Range(0, block.Length).OrderBy(_ => random.Next()).Take(8)) block[position] ^= random.Next(1, 256);
            if (ReedSolomonDecoder.Decode(GaloisField.QrCode, block, 8) < 0) failures++;
        }

        // Eight errors with eight check words is beyond correction; almost all must be detected.
        Assert.True(failures >= 45, $"{failures} of 50 detected");
    }
}
