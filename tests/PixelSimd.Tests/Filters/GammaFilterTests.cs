using PixelSimd.Filters;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class GammaFilterTests
{
    public static TheoryData<int, int> OddAndDiverseResolutions => new()
    {
        { 1, 1 },
        { 2, 2 },
        { 7, 5 },
        { 17, 13 },
        { 63, 31 },
        { 127, 65 },
        { 300, 300 },
        { 319, 241 }
    };

    [Fact]
    public void ConstructorAndProperty_ClampGammaToValidRange()
    {
        var defaultFilter = new GammaFilter();
        Assert.Equal(1.0, defaultFilter.Gamma);

        Assert.Equal(0.01, new GammaFilter(-5.0).Gamma);
        Assert.Equal(0.01, new GammaFilter(0.0).Gamma);
        Assert.Equal(0.01, new GammaFilter(0.005).Gamma);
        Assert.Equal(10.0, new GammaFilter(10.5).Gamma);
        Assert.Equal(1.0, new GammaFilter(double.NaN).Gamma);
        Assert.Equal(0.01, new GammaFilter(double.NegativeInfinity).Gamma);
        Assert.Equal(10.0, new GammaFilter(double.PositiveInfinity).Gamma);

        var filter = new GammaFilter();
        filter.Gamma = 0.001;
        Assert.Equal(0.01, filter.Gamma);

        filter.Gamma = 25.0;
        Assert.Equal(10.0, filter.Gamma);

        filter.Gamma = double.NaN;
        Assert.Equal(1.0, filter.Gamma);

        filter.Gamma = double.NegativeInfinity;
        Assert.Equal(0.01, filter.Gamma);

        filter.Gamma = double.PositiveInfinity;
        Assert.Equal(10.0, filter.Gamma);

        filter.Gamma = 2.2;
        Assert.Equal(2.2, filter.Gamma);
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new GammaFilter(2.2);
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
    }

    [Fact]
    public void Apply_DefaultGamma_IsExactNoOp()
    {
        var source = TestImageFactory.CreateNoise(65, 33, seed: 5);
        var actual = TestImageFactory.Clone(source);

        new GammaFilter().Apply(actual);

        Assert.Equal(source.Pixels, actual.Pixels);
    }

    [Fact]
    public void Apply_EmptyAndTinyBuffers_HandleEdgeCases()
    {
        var filter = new GammaFilter(2.2);

        var empty = new ImageBuffer(0, 0, []);
        filter.Apply(empty);
        Assert.Empty(empty.Pixels);

        var tiny1 = TestImageFactory.CreateNoise(1, 1, seed: 11);
        var tiny1Expected = ReferenceGamma(tiny1, 2.2);
        filter.Apply(tiny1);
        Assert.Equal(tiny1Expected.Pixels, tiny1.Pixels);

        var tiny2 = TestImageFactory.CreateNoise(2, 2, seed: 12);
        var tiny2Expected = ReferenceGamma(tiny2, 2.2);
        filter.Apply(tiny2);
        Assert.Equal(tiny2Expected.Pixels, tiny2.Pixels);
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(2.2)]
    [InlineData(5.0)]
    [InlineData(10.0)]
    public void Apply_EndpointsZeroAnd255_RemainFixedAcrossAllGammas(double gamma)
    {
        var buffer = new ImageBuffer(2, 1, [
            new PixelData(0, 0, 0, 42),
            new PixelData(255, 255, 255, 199)
        ]);

        new GammaFilter(gamma).Apply(buffer);

        Assert.Equal(new PixelData(0, 0, 0, 42), buffer.Pixels[0]);
        Assert.Equal(new PixelData(255, 255, 255, 199), buffer.Pixels[1]);
    }

    [Fact]
    public void Apply_GammaDirection_BrightensAboveOneAndDarkensBelowOne()
    {
        var midtone = new PixelData(128, 96, 160, 210);

        var brightened = TestImageFactory.CreateSolid(4, 4, midtone);
        new GammaFilter(2.2).Apply(brightened);
        foreach (var p in brightened.Pixels)
        {
            Assert.True(p.R > midtone.R);
            Assert.True(p.G > midtone.G);
            Assert.True(p.B > midtone.B);
            Assert.Equal(midtone.A, p.A);
        }

        var darkened = TestImageFactory.CreateSolid(4, 4, midtone);
        new GammaFilter(0.45).Apply(darkened);
        foreach (var p in darkened.Pixels)
        {
            Assert.True(p.R < midtone.R);
            Assert.True(p.G < midtone.G);
            Assert.True(p.B < midtone.B);
            Assert.Equal(midtone.A, p.A);
        }
    }

    [Theory]
    [MemberData(nameof(OddAndDiverseResolutions))]
    public void Apply_PreservesAlphaChannel_AcrossDiverseAndParallelResolutions(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 123);
        var actual = TestImageFactory.Clone(source);

        new GammaFilter(2.2).Apply(actual);

        for (int i = 0; i < source.Pixels.Length; i++)
            Assert.Equal(source.Pixels[i].A, actual.Pixels[i].A);
    }

    [Theory]
    [InlineData(17, 13, 2.2)]
    [InlineData(127, 65, 0.45)]
    [InlineData(300, 300, 1.8)]
    [InlineData(640, 480, 0.7)]
    public void Apply_MatchesExactScalarOracle(int width, int height, double gamma)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 42);
        var expected = ReferenceGamma(source, gamma);
        var actual = TestImageFactory.Clone(source);

        new GammaFilter(gamma).Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.Equal(0, metrics.MaxChannelDelta);
    }

    [Theory]
    [MemberData(nameof(OddAndDiverseResolutions))]
    public void Apply_IsDeterministic_AcrossRepeatedRuns(int width, int height)
    {
        var source = TestImageFactory.CreateGradient(width, height);
        var run1 = TestImageFactory.Clone(source);
        var run2 = TestImageFactory.Clone(source);
        var filter = new GammaFilter(1.75);

        filter.Apply(run1);
        filter.Apply(run2);

        Assert.Equal(run1.Pixels, run2.Pixels);
    }

    [Fact]
    public void FluentGammaExtension_AppliesInPlaceAndReturnsSameBuffer()
    {
        var source = TestImageFactory.CreateNoise(63, 37, seed: 99);
        var expected = TestImageFactory.Clone(source);
        new GammaFilter(2.2).Apply(expected);

        var actual = TestImageFactory.Clone(source);
        ImageBuffer returned = actual.Gamma(2.2);

        Assert.Same(actual, returned);
        Assert.Equal(expected.Pixels, actual.Pixels);

        var unchanged = TestImageFactory.Clone(source);
        Assert.Same(unchanged, unchanged.Gamma());
        Assert.Equal(source.Pixels, unchanged.Pixels);
    }

    private static ImageBuffer ReferenceGamma(ImageBuffer source, double gamma)
    {
        var result = TestImageFactory.Clone(source);
        double invGamma = 1.0 / gamma;

        for (int i = 0; i < result.Pixels.Length; i++)
        {
            PixelData p = result.Pixels[i];
            byte r = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Pow(p.R / 255.0, invGamma)), 0, 255);
            byte g = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Pow(p.G / 255.0, invGamma)), 0, 255);
            byte b = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Pow(p.B / 255.0, invGamma)), 0, 255);
            result.Pixels[i] = new PixelData(r, g, b, p.A);
        }

        return result;
    }
}
