using PixelSimd.Filters;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class GaussianNoiseFilterTests
{
    [Fact]
    public void ConstructorAndProperties_ClampSigmaToValidRange()
    {
        var filter = new GaussianNoiseFilter();
        Assert.Equal(0.05, filter.Sigma);
        Assert.Equal(0, filter.Seed);
        Assert.False(filter.Monochrome);

        filter.Sigma = -0.5;
        Assert.Equal(0.0, filter.Sigma);

        filter.Sigma = 2.0;
        Assert.Equal(1.0, filter.Sigma);

        filter.Sigma = double.NaN;
        Assert.Equal(0.0, filter.Sigma);
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new GaussianNoiseFilter();
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
    }

    [Fact]
    public void Apply_ZeroSigmaOrEmptyBuffer_IsNoOp()
    {
        var empty = ImageBuffer.Create(0, 0);
        new GaussianNoiseFilter(0.1, seed: 7).Apply(empty);
        Assert.Empty(empty.Pixels);

        var source = TestImageFactory.CreateGradient(33, 21);
        var actual = TestImageFactory.Clone(source);
        new GaussianNoiseFilter(0.0, seed: 7).Apply(actual);
        Assert.Equal(source.Pixels, actual.Pixels);
    }

    [Fact]
    public void Apply_PreservesAlphaChannel()
    {
        var source = TestImageFactory.CreateNoise(65, 37, seed: 11);
        var actual = TestImageFactory.Clone(source);

        new GaussianNoiseFilter(0.1, seed: 99, monochrome: false).Apply(actual);

        for (int i = 0; i < source.Pixels.Length; i++)
            Assert.Equal(source.Pixels[i].A, actual.Pixels[i].A);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_IsDeterministicAcrossRepeatedRunsAndSequentialVsParallel(bool monochrome)
    {
        var source = TestImageFactory.CreateSolid(300, 300, new PixelData(128, 128, 128, 200));
        var seq = TestImageFactory.Clone(source);
        var par1 = TestImageFactory.Clone(source);
        var par2 = TestImageFactory.Clone(source);

        var filter = new GaussianNoiseFilter(0.08, seed: 1337, monochrome: monochrome);
        filter.ApplyCore(seq, allowParallel: false);
        filter.ApplyCore(par1, allowParallel: true);
        filter.ApplyCore(par2, allowParallel: true);

        Assert.Equal(seq.Pixels, par1.Pixels);
        Assert.Equal(par1.Pixels, par2.Pixels);
    }

    [Fact]
    public void Apply_DifferentSeeds_ProduceDifferentOutputs()
    {
        var source = TestImageFactory.CreateSolid(64, 64, new PixelData(128, 128, 128, 255));
        var a = TestImageFactory.Clone(source);
        var b = TestImageFactory.Clone(source);

        new GaussianNoiseFilter(0.1, seed: 1).Apply(a);
        new GaussianNoiseFilter(0.1, seed: 2).Apply(b);

        Assert.NotEqual(a.Pixels, b.Pixels);
    }

    [Fact]
    public void Apply_Monochrome_KeepsGrayscalePixelsGrayscale()
    {
        var image = TestImageFactory.CreateSolid(63, 47, new PixelData(120, 120, 120, 255));

        image.GaussianNoise(sigma: 0.1, seed: 42, monochrome: true);

        Assert.All(image.Pixels, p =>
        {
            Assert.Equal(p.R, p.G);
            Assert.Equal(p.R, p.B);
        });
    }

    [Fact]
    public void Apply_LargerSigma_MonotonicallyIncreasesVariance()
    {
        double[] sigmas = [0.02, 0.08, 0.20];
        double previousStdDev = 0.0;

        foreach (double sigma in sigmas)
        {
            var image = TestImageFactory.CreateSolid(128, 128, new PixelData(128, 128, 128, 255));
            new GaussianNoiseFilter(sigma, seed: 7, monochrome: true).Apply(image);

            double sumSq = 0.0;
            foreach (PixelData p in image.Pixels)
            {
                double d = p.R - 128.0;
                sumSq += d * d;
            }

            double stdDev = Math.Sqrt(sumSq / image.Pixels.Length);
            Assert.True(stdDev > previousStdDev, $"Expected stdDev ({stdDev:F2}) > previous ({previousStdDev:F2})");
            previousStdDev = stdDev;
        }
    }
}
