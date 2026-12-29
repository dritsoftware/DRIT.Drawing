using System;
using DRIT.Drawing.Codecs.Jpeg;

namespace DRIT.Drawing.Tests.Codecs.Jpeg;

[TestClass]
public sealed class ReducedIdctTests
{
    /// <summary>The reduced transform written out in full, with no shortcut for zero coefficients: the area average of the 8x8 transform.</summary>
    private static byte[] Dense(int[] coeffs, int n)
    {
        int group = 8 / n;
        var box = new double[n * 8];
        for (int k = 0; k < n; k++)
            for (int u = 0; u < 8; u++)
            {
                double sum = 0;
                for (int x = k * group; x < (k + 1) * group; x++)
                    sum += Math.Cos((2 * x + 1) * u * Math.PI / 16.0);
                double weight = 0.5 * (u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0) * sum / group;
                box[k * 8 + u] = Math.Abs(weight) < 1e-12 ? 0.0 : weight;
            }

        var temp = new double[8 * n];
        for (int v = 0; v < 8; v++)
            for (int k = 0; k < n; k++)
            {
                double sum = 0;
                for (int u = 0; u < 8; u++)
                    sum += box[k * 8 + u] * coeffs[v * 8 + u];
                temp[v * n + k] = sum;
            }
        var result = new byte[n * n];
        for (int j = 0; j < n; j++)
            for (int k = 0; k < n; k++)
            {
                double sum = 0;
                for (int v = 0; v < 8; v++)
                    sum += box[j * 8 + v] * temp[v * n + k];
                result[j * n + k] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(sum) + 128));
            }
        return result;
    }

    [DataTestMethod]
    [DataRow(2)]
    [DataRow(4)]
    public void ReducedTransform_GivesTheSamplesOfTheDenseSumsForBlocksOfEverySparsity(int n)
    {
        var random = new Random(n);
        var coeffs = new int[64];
        var actual = new byte[64];
        for (int round = 0; round < 4000; round++)
        {
            Array.Clear(coeffs, 0, 64);
            int count = round % 5 == 0 ? 0 : round % 7 == 0 ? 64 : random.Next(1, 20);
            for (int i = 0; i < count; i++)
                coeffs[round % 7 == 0 ? i : random.Next(64)] = random.Next(-1024, 1024);
            if (round % 11 == 0)
                coeffs[0] = random.Next(-8, 8) * 4;     // sums that land on a rounding tie

            IdctTransform.TransformReducedBlock(coeffs, n, actual);
            byte[] expected = Dense(coeffs, n);
            for (int i = 0; i < n * n; i++)
                Assert.AreEqual(expected[i], actual[i], $"round {round}, sample {i}");
        }
    }
}
