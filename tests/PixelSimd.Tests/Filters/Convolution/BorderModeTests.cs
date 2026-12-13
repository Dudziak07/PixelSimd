using PixelSimd.Filters;
using PixelSimd.Filters.Convolution;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters.Convolution;

public class BorderModeTests
{
    private sealed class Custom5x5BoxFilter : ConvolutionFilterBase
    {
        public Custom5x5BoxFilter()
        {
        }

        public Custom5x5BoxFilter(BorderMode borderMode) : base(borderMode)
        {
        }

        protected override double[,] Kernel { get; } =
        {
            { 1, 1, 1, 1, 1 },
            { 1, 1, 1, 1, 1 },
            { 1, 1, 1, 1, 1 },
            { 1, 1, 1, 1, 1 },
            { 1, 1, 1, 1, 1 }
        };

        protected override double Factor => 1.0 / 25.0;
    }

    public static TheoryData<BorderMode> AllBorderModes => new()
    {
        BorderMode.Clamp,
        BorderMode.Reflect,
        BorderMode.Preserve
    };

    [Fact]
    public void DefaultBorderModes_MatchStandardConventions()
    {
        Assert.Equal(BorderMode.Clamp, new BoxBlurFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, new GaussianBlurFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, GaussianBlurFilter.FromSigma(2.0).BorderMode);
        Assert.Equal(BorderMode.Clamp, new SharpenFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, new UnsharpMaskFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, new MedianFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, new BilateralFilter().BorderMode);
        Assert.Equal(BorderMode.Clamp, BilateralFilter.FromSigmas(1.5, 35.0).BorderMode);
        Assert.Equal(BorderMode.Clamp, new Custom5x5BoxFilter().BorderMode);

        Assert.Equal(BorderMode.Reflect, new EdgeDetectionFilter().BorderMode);
        Assert.Equal(BorderMode.Reflect, new SobelEdgeFilter().BorderMode);
    }

    [Fact]
    public void InvalidBorderMode_ThrowsArgumentOutOfRangeException()
    {
        var invalid = (BorderMode)999;
        var buffer = TestImageFactory.CreateSolid(4, 4, new PixelData(10, 20, 30, 255));

        Assert.Throws<ArgumentOutOfRangeException>(() => new BoxBlurFilter(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoxBlurFilter { BorderMode = invalid });
        Assert.Throws<ArgumentOutOfRangeException>(() => new EdgeDetectionFilter(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SharpenFilter(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SobelEdgeFilter(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GaussianBlurFilter(5, 1.4, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => GaussianBlurFilter.FromSigma(1.4, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnsharpMaskFilter(1.4, 1.0, 0, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MedianFilter(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MedianFilter(5, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BilateralFilter(5, 1.5, 35.0, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => BilateralFilter.FromSigmas(1.5, 35.0, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Custom5x5BoxFilter(invalid));

        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.BoxBlur(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.GaussianBlur(borderMode: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.EdgeDetection(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Sharpen(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.SobelEdge(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.UnsharpMask(borderMode: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Median(borderMode: invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Bilateral(borderMode: invalid));
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void BoxBlurAndEdgeDetection_MatchFullReferenceOracle_IncludingBorders(BorderMode borderMode)
    {
        var source = TestImageFactory.CreateNoise(67, 43, seed: 401);

        var boxExpected = ReferenceFilterOracles.ReferenceBoxBlur3x3(source, borderMode);
        var boxActual = TestImageFactory.Clone(source);
        new BoxBlurFilter(borderMode).Apply(boxActual);
        Assert.True(TestImageFactory.Compare(boxExpected, boxActual).MaxChannelDelta <= 1);

        var edgeExpected = ReferenceFilterOracles.ReferenceEdgeDetection3x3(source, borderMode);
        var edgeActual = TestImageFactory.Clone(source);
        new EdgeDetectionFilter(borderMode).Apply(edgeActual);
        Assert.True(TestImageFactory.Compare(edgeExpected, edgeActual).MaxChannelDelta <= 1);
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void GaussianBlur_MatchesFull2DReferenceOracle_IncludingBorders(BorderMode borderMode)
    {
        const int width = 73;
        const int height = 59;
        const int kernelSize = 15;
        const double sigma = 4.0;

        var source = TestImageFactory.CreateCheckerboard(width, height, cellSize: 4);
        var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma, borderMode);

        var actual = TestImageFactory.Clone(source);
        new GaussianBlurFilter(kernelSize, sigma, borderMode).Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Gaussian ({borderMode}) max delta: {metrics.MaxChannelDelta}");
        Assert.True(metrics.PsnrDb >= 48.0 || double.IsPositiveInfinity(metrics.PsnrDb));
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void GaussianBlur_WideStripTiled_MatchesFull2DReferenceOracle(BorderMode borderMode)
    {
        // Width 1050 with KernelSize 63 (radius 31) forces a narrow final strip (26 px < radius 31),
        // exercising both left-halo preservation and reflected right-halo fallback into curLeftHalo.
        const int width = 1050;
        const int height = 70;
        const int kernelSize = 63;
        const double sigma = 10.0;

        var source = TestImageFactory.CreateNoise(width, height, seed: 733);
        var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma, borderMode);

        var actual = TestImageFactory.Clone(source);
        new GaussianBlurFilter(kernelSize, sigma, borderMode).Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Wide tiled Gaussian ({borderMode}) max delta: {metrics.MaxChannelDelta}");
        for (int i = 0; i < source.Pixels.Length; i++)
            Assert.Equal(source.Pixels[i].A, actual.Pixels[i].A);
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void GaussianBlur_ParallelBands_MatchFull2DReferenceOracle(BorderMode borderMode)
    {
        // > 65,536 px triggers multi-band Parallel.For seam and tail snapshots.
        const int width = 320;
        const int height = 250;
        const int kernelSize = 15;
        const double sigma = 3.5;

        var source = TestImageFactory.CreateNoise(width, height, seed: 809);
        var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma, borderMode);

        var actual = TestImageFactory.Clone(source);
        new GaussianBlurFilter(kernelSize, sigma, borderMode).Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Parallel Gaussian ({borderMode}) max delta: {metrics.MaxChannelDelta}");
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void CustomConvolutionFilterBase_MatchesReference_IncludingBorders(BorderMode borderMode)
    {
        var source = TestImageFactory.CreateNoise(41, 35, seed: 55);
        var actual = TestImageFactory.Clone(source);
        new Custom5x5BoxFilter(borderMode).Apply(actual);

        if (borderMode == BorderMode.Preserve)
        {
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    if (x < 2 || x >= source.Width - 2 || y < 2 || y >= source.Height - 2)
                        Assert.Equal(source.Pixels[y * source.Width + x], actual.Pixels[y * source.Width + x]);
                }
            }
            return;
        }

        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                double sumR = 0, sumG = 0, sumB = 0;
                for (int ky = -2; ky <= 2; ky++)
                {
                    int sy = ReferenceFilterOracles.MapCoord(y + ky, source.Height, borderMode);
                    for (int kx = -2; kx <= 2; kx++)
                    {
                        int sx = ReferenceFilterOracles.MapCoord(x + kx, source.Width, borderMode);
                        PixelData p = source.Pixels[sy * source.Width + sx];
                        sumR += p.R;
                        sumG += p.G;
                        sumB += p.B;
                    }
                }

                PixelData orig = source.Pixels[y * source.Width + x];
                var expected = new PixelData(
                    (byte)Math.Clamp(sumR / 25.0, 0, 255),
                    (byte)Math.Clamp(sumG / 25.0, 0, 255),
                    (byte)Math.Clamp(sumB / 25.0, 0, 255),
                    orig.A);
                Assert.Equal(expected, actual.Pixels[y * source.Width + x]);
            }
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 9)]
    [InlineData(9, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 7)]
    public void TinyAndSubKernelImages_WithClampAndReflect_MatchFull2DGaussianOracle(int width, int height)
    {
        const int kernelSize = 15;
        const double sigma = 3.0;
        var source = TestImageFactory.CreateNoise(width, height, seed: width * 31 + height);

        foreach (BorderMode mode in new[] { BorderMode.Clamp, BorderMode.Reflect })
        {
            var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma, mode);
            var actual = TestImageFactory.Clone(source);
            new GaussianBlurFilter(kernelSize, sigma, mode).Apply(actual);

            var metrics = TestImageFactory.Compare(expected, actual);
            Assert.True(metrics.MaxChannelDelta <= 1, $"Tiny {width}x{height} ({mode}) max delta: {metrics.MaxChannelDelta}");
        }
    }

    [Fact]
    public void ReflectDiffersFromClampOn3x3EdgeFilters()
    {
        // Horizontal linear ramp [0, 30, 60, 90]:
        // Under Clamp, left neighbor at x=0 is 0; under Reflect, left neighbor at x=0 is 30.
        var pixels = new PixelData[4 * 4];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                byte v = (byte)(x * 30);
                pixels[y * 4 + x] = new PixelData(v, v, v, 255);
            }
        }

        var clampSobel = new ImageBuffer(4, 4, (PixelData[])pixels.Clone());
        var reflectSobel = new ImageBuffer(4, 4, (PixelData[])pixels.Clone());
        new SobelEdgeFilter(BorderMode.Clamp).Apply(clampSobel);
        new SobelEdgeFilter(BorderMode.Reflect).Apply(reflectSobel);

        Assert.NotEqual(clampSobel.Pixels[0], reflectSobel.Pixels[0]);
        Assert.Equal(0, reflectSobel.Pixels[0].R);
        Assert.True(clampSobel.Pixels[0].R > 0);
    }

    [Theory]
    [MemberData(nameof(AllBorderModes))]
    public void FluentExtensions_PassBorderModeIdenticallyToFilters(BorderMode borderMode)
    {
        var source = TestImageFactory.CreateNoise(29, 23, seed: 612);

        AssertFluentMatches(source, b => b.BoxBlur(borderMode), new BoxBlurFilter(borderMode));
        AssertFluentMatches(source, b => b.GaussianBlur(7, 2.0, borderMode), new GaussianBlurFilter(7, 2.0, borderMode));
        AssertFluentMatches(source, b => b.EdgeDetection(borderMode), new EdgeDetectionFilter(borderMode));
        AssertFluentMatches(source, b => b.Sharpen(borderMode), new SharpenFilter(borderMode));
        AssertFluentMatches(source, b => b.SobelEdge(borderMode), new SobelEdgeFilter(borderMode));
        AssertFluentMatches(source, b => b.UnsharpMask(1.4, 1.5, 4, borderMode), new UnsharpMaskFilter(1.4, 1.5, 4, borderMode));
        AssertFluentMatches(source, b => b.Median(5, borderMode), new MedianFilter(5, borderMode));
    }

    private static void AssertFluentMatches(ImageBuffer source, Func<ImageBuffer, ImageBuffer> extensionCall, IFilter filter)
    {
        var ext = TestImageFactory.Clone(source);
        var cls = TestImageFactory.Clone(source);

        var returned = extensionCall(ext);
        filter.Apply(cls);

        Assert.Same(ext, returned);
        Assert.Equal(cls.Pixels, ext.Pixels);
    }
}
