using PixelSimd.Filters;
using PixelSimd.Filters.Convolution;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class BilateralFilterTests
{
    [Fact]
    public void Constructor_Default_SetsExpectedDefaults()
    {
        var filter = new BilateralFilter();

        Assert.Equal(5, filter.KernelSize);
        Assert.Equal(1.5, filter.SigmaSpace);
        Assert.Equal(35.0, filter.SigmaRange);
        Assert.Equal(BorderMode.Clamp, filter.BorderMode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(30)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(101)]
    public void Constructor_InvalidKernelSize_ThrowsArgumentOutOfRangeException(int kernelSize)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BilateralFilter(kernelSize));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Constructor_AndFromSigmas_InvalidSigmaSpace_ThrowsArgumentOutOfRangeException(double sigmaSpace)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BilateralFilter(5, sigmaSpace, 35.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BilateralFilter.FromSigmas(sigmaSpace, 35.0));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Constructor_AndFromSigmas_InvalidSigmaRange_ThrowsArgumentOutOfRangeException(double sigmaRange)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BilateralFilter(5, 1.5, sigmaRange));
        Assert.Throws<ArgumentOutOfRangeException>(() => BilateralFilter.FromSigmas(1.5, sigmaRange));
    }

    [Theory]
    [InlineData(0.1, 3)]
    [InlineData(0.5, 3)]
    [InlineData(1.0, 5)]
    [InlineData(1.5, 7)]
    [InlineData(2.0, 9)]
    [InlineData(7.0, 29)]
    [InlineData(7.5, 31)]
    [InlineData(10.0, 31)]
    [InlineData(1e12, 31)]
    public void FromSigmas_ComputesExpectedKernelSize(double sigmaSpace, int expectedKernelSize)
    {
        var filter = BilateralFilter.FromSigmas(sigmaSpace, 35.0, BorderMode.Reflect);

        Assert.Equal(expectedKernelSize, filter.KernelSize);
        Assert.Equal(sigmaSpace, filter.SigmaSpace);
        Assert.Equal(35.0, filter.SigmaRange);
        Assert.Equal(BorderMode.Reflect, filter.BorderMode);
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new BilateralFilter();
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
        Assert.Throws<ArgumentNullException>(() => ImageBufferExtensions.Bilateral(null!));
    }

    [Theory]
    [InlineData(0, 0, 5)]
    [InlineData(1, 1, 3)]
    [InlineData(2, 2, 3)]
    [InlineData(4, 4, 5)]
    [InlineData(6, 10, 7)]
    public void Apply_TooSmallOrEmptyBuffer_WithPreserveBorder_LeavesPixelsUntouched(int width, int height, int kernelSize)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 303);
        var expected = (PixelData[])source.Pixels.Clone();

        new BilateralFilter(kernelSize, 1.5, 35.0, BorderMode.Preserve).Apply(source);

        Assert.Equal(expected, source.Pixels);
    }

    [Theory]
    [InlineData(1, 1, 5, BorderMode.Clamp)]
    [InlineData(1, 1, 5, BorderMode.Reflect)]
    [InlineData(2, 2, 5, BorderMode.Clamp)]
    [InlineData(2, 2, 5, BorderMode.Reflect)]
    public void Apply_SubKernelBuffer_WithClampAndReflect_MatchesReference(int width, int height, int kernelSize, BorderMode borderMode)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 505 + width);
        var expected = ReferenceBilateral(source, kernelSize, sigmaSpace: 1.5, sigmaRange: 35.0, borderMode);
        var actual = TestImageFactory.Clone(source);

        new BilateralFilter(kernelSize, sigmaSpace: 1.5, sigmaRange: 35.0, borderMode).Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.True(metrics.MaxChannelDelta <= 1, $"{width}x{height} ({borderMode}) max delta: {metrics.MaxChannelDelta}");
    }

    [Fact]
    public void Apply_AndFromSigmas_ExtremeSigmas_DoNotThrowOrProduceNaN()
    {
        var source = TestImageFactory.CreateNoise(33, 25, seed: 808);
        byte[] expectedAlpha = source.Pixels.Select(p => p.A).ToArray();

        var tiny = new BilateralFilter(5, sigmaSpace: 1e-6, sigmaRange: 1e-6);
        var huge = new BilateralFilter(5, sigmaSpace: 1e6, sigmaRange: 1e6);
        var eps = new BilateralFilter(3, sigmaSpace: double.Epsilon, sigmaRange: double.Epsilon);
        var maxSigma = BilateralFilter.FromSigmas(double.MaxValue, 35.0);

        Assert.Equal(31, maxSigma.KernelSize);

        foreach (var filter in new[] { tiny, huge, eps, maxSigma })
        {
            var buf = TestImageFactory.Clone(source);
            filter.Apply(buf);
            for (int i = 0; i < buf.Pixels.Length; i++)
                Assert.Equal(expectedAlpha[i], buf.Pixels[i].A);
        }
    }

    [Theory]
    [InlineData(3, BorderMode.Clamp)]
    [InlineData(3, BorderMode.Reflect)]
    [InlineData(3, BorderMode.Preserve)]
    [InlineData(5, BorderMode.Clamp)]
    [InlineData(5, BorderMode.Reflect)]
    [InlineData(5, BorderMode.Preserve)]
    [InlineData(7, BorderMode.Clamp)]
    [InlineData(7, BorderMode.Reflect)]
    [InlineData(7, BorderMode.Preserve)]
    public void Apply_ConstantImage_RemainsBitIdenticalAcrossAllBorderModes(int kernelSize, BorderMode borderMode)
    {
        var color = new PixelData(73, 149, 211, 180);
        var image = TestImageFactory.CreateSolid(41, 33, color);

        new BilateralFilter(kernelSize, 2.0, 30.0, borderMode).Apply(image);

        Assert.All(image.Pixels, p => Assert.Equal(color, p));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(15)]
    public void Apply_PreservesAlphaChannelAcrossEntireImage(int kernelSize)
    {
        var source = TestImageFactory.CreateNoise(67, 45, seed: 777 + kernelSize);
        byte[] expectedAlpha = source.Pixels.Select(p => p.A).ToArray();

        new BilateralFilter(kernelSize, 2.0, 35.0, BorderMode.Clamp).Apply(source);

        for (int i = 0; i < source.Pixels.Length; i++)
            Assert.Equal(expectedAlpha[i], source.Pixels[i].A);
    }

    [Fact]
    public void Apply_StepEdgeWithAwgn_PreservesSharpEdgeAndReducesFlatNoiseVariance()
    {
        const int width = 128;
        const int height = 64;
        const int splitX = 64;

        var pixels = new PixelData[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte v = x < splitX ? (byte)40 : (byte)220;
                pixels[y * width + x] = new PixelData(v, v, v, 255);
            }
        }

        var noisy = new ImageBuffer(width, height, pixels);
        new GaussianNoiseFilter(sigma: 0.04, seed: 42, monochrome: false).Apply(noisy);
        var filtered = TestImageFactory.Clone(noisy);

        new BilateralFilter(kernelSize: 7, sigmaSpace: 2.0, sigmaRange: 15.0, BorderMode.Clamp).Apply(filtered);

        double noisyVar = ComputeRegionVariance(noisy, xStart: 6, xEnd: splitX - 8, yStart: 6, yEnd: height - 6);
        double filteredVar = ComputeRegionVariance(filtered, xStart: 6, xEnd: splitX - 8, yStart: 6, yEnd: height - 6);

        Assert.True(filteredVar < noisyVar * 0.5, $"Expected variance drop: noisy={noisyVar:F2}, filtered={filteredVar:F2}");

        double leftEdgeMean = ComputeColumnMean(filtered, splitX - 1);
        double rightEdgeMean = ComputeColumnMean(filtered, splitX);

        Assert.InRange(leftEdgeMean, 30.0, 55.0);
        Assert.InRange(rightEdgeMean, 205.0, 230.0);
        Assert.True(rightEdgeMean - leftEdgeMean >= 150.0, $"Edge blurred too much: jump={rightEdgeMean - leftEdgeMean:F2}");
    }

    [Theory]
    [InlineData(BorderMode.Clamp)]
    [InlineData(BorderMode.Reflect)]
    [InlineData(BorderMode.Preserve)]
    public void Apply_LargeSigmaRange_ConvergesTowardGaussianBlur(BorderMode borderMode)
    {
        const int width = 67;
        const int height = 53;
        const int kernelSize = 7;
        const double sigmaSpace = 1.5;

        var source = TestImageFactory.CreateRadialTarget(width, height);
        var gaussian = TestImageFactory.Clone(source);
        var bilateral = TestImageFactory.Clone(source);

        new GaussianBlurFilter(kernelSize, sigmaSpace, borderMode).Apply(gaussian);
        new BilateralFilter(kernelSize, sigmaSpace, sigmaRange: 1000.0, borderMode).Apply(bilateral);

        var metrics = TestImageFactory.Compare(gaussian, bilateral);
        Assert.True(metrics.MaxChannelDelta <= 2, $"({borderMode}) max delta: {metrics.MaxChannelDelta}");
        Assert.True(metrics.PsnrDb >= 45.0 || double.IsPositiveInfinity(metrics.PsnrDb), $"({borderMode}) PSNR: {metrics.PsnrDb:F2} dB");
    }

    [Theory]
    [InlineData(3, 19, 17)]
    [InlineData(5, 39, 27)]
    [InlineData(7, 67, 43)]
    [InlineData(5, 290, 250)] // > 65,536 px (parallel bands + AVX-512/AVX2 + scalar tail)
    public void Apply_MatchesDoublePrecisionReferenceOracle(int kernelSize, int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: kernelSize * 97 + width);

        foreach (BorderMode mode in new[] { BorderMode.Clamp, BorderMode.Reflect, BorderMode.Preserve })
        {
            var expected = ReferenceBilateral(source, kernelSize, sigmaSpace: 1.8, sigmaRange: 35.0, mode);
            var actual = TestImageFactory.Clone(source);

            new BilateralFilter(kernelSize, sigmaSpace: 1.8, sigmaRange: 35.0, mode).Apply(actual);

            var metrics = TestImageFactory.Compare(expected, actual);
            Assert.True(metrics.MaxChannelDelta <= 1, $"K={kernelSize}, {width}x{height}, {mode}: max delta {metrics.MaxChannelDelta}");
        }
    }

    [Fact]
    public void Apply_IsDeterministicAcrossRepeatedParallelRuns()
    {
        var source = TestImageFactory.CreateNoise(280, 260, seed: 4242);
        var buf1 = TestImageFactory.Clone(source);
        var buf2 = TestImageFactory.Clone(source);

        var filter = new BilateralFilter(kernelSize: 5, sigmaSpace: 1.5, sigmaRange: 35.0, BorderMode.Clamp);
        filter.Apply(buf1);
        filter.Apply(buf2);

        Assert.Equal(buf1.Pixels, buf2.Pixels);
    }

    [Fact]
    public void BilateralExtension_ReturnsSameBufferAndMatchesFilter()
    {
        var source = TestImageFactory.CreateNoise(43, 31, seed: 99);
        var extBuf = TestImageFactory.Clone(source);
        var clsBuf = TestImageFactory.Clone(source);

        ImageBuffer returned = extBuf.Bilateral(kernelSize: 7, sigmaSpace: 2.0, sigmaRange: 40.0, BorderMode.Reflect);
        new BilateralFilter(kernelSize: 7, sigmaSpace: 2.0, sigmaRange: 40.0, BorderMode.Reflect).Apply(clsBuf);

        Assert.Same(extBuf, returned);
        Assert.Equal(clsBuf.Pixels, extBuf.Pixels);
    }

    private static double ComputeRegionVariance(ImageBuffer buffer, int xStart, int xEnd, int yStart, int yEnd)
    {
        int count = (xEnd - xStart) * (yEnd - yStart);
        double sum = 0.0;
        double sumSq = 0.0;

        for (int y = yStart; y < yEnd; y++)
        {
            for (int x = xStart; x < xEnd; x++)
            {
                double v = buffer.Pixels[y * buffer.Width + x].R;
                sum += v;
                sumSq += v * v;
            }
        }

        double mean = sum / count;
        return sumSq / count - mean * mean;
    }

    private static double ComputeColumnMean(ImageBuffer buffer, int x)
    {
        double sum = 0.0;
        for (int y = 0; y < buffer.Height; y++)
            sum += buffer.Pixels[y * buffer.Width + x].R;
        return sum / buffer.Height;
    }

    private static ImageBuffer ReferenceBilateral(
        ImageBuffer source,
        int kernelSize,
        double sigmaSpace,
        double sigmaRange,
        BorderMode borderMode)
    {
        var dst = TestImageFactory.Clone(source);
        int w = source.Width;
        int h = source.Height;
        int radius = kernelSize / 2;

        if (w <= 0 || h <= 0)
            return dst;
        if (borderMode == BorderMode.Preserve && (w < kernelSize || h < kernelSize))
            return dst;

        int yStart = borderMode == BorderMode.Preserve ? radius : 0;
        int yEnd = borderMode == BorderMode.Preserve ? h - radius : h;
        int xStart = borderMode == BorderMode.Preserve ? radius : 0;
        int xEnd = borderMode == BorderMode.Preserve ? w - radius : w;

        double twoSigmaSpace2 = 2.0 * sigmaSpace * sigmaSpace;
        double eighteenSigmaRange2 = 18.0 * sigmaRange * sigmaRange;

        for (int y = yStart; y < yEnd; y++)
        {
            for (int x = xStart; x < xEnd; x++)
            {
                PixelData center = source.Pixels[y * w + x];
                double sumR = 0.0, sumG = 0.0, sumB = 0.0, sumW = 0.0;

                for (int dy = -radius; dy <= radius; dy++)
                {
                    int sy = borderMode == BorderMode.Preserve
                        ? y + dy
                        : ReferenceFilterOracles.MapCoord(y + dy, h, borderMode);

                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int sx = borderMode == BorderMode.Preserve
                            ? x + dx
                            : ReferenceFilterOracles.MapCoord(x + dx, w, borderMode);

                        PixelData q = source.Pixels[sy * w + sx];
                        double ws = Math.Exp(-(dx * dx + dy * dy) / twoSigmaSpace2);
                        int s = Math.Abs(q.R - center.R) + Math.Abs(q.G - center.G) + Math.Abs(q.B - center.B);
                        double wr = Math.Exp(-(s * s) / eighteenSigmaRange2);
                        double weight = ws * wr;

                        sumW += weight;
                        sumR += weight * q.R;
                        sumG += weight * q.G;
                        sumB += weight * q.B;
                    }
                }

                dst.Pixels[y * w + x] = new PixelData(
                    (byte)Math.Clamp((int)(sumR / sumW + 0.5), 0, 255),
                    (byte)Math.Clamp((int)(sumG / sumW + 0.5), 0, 255),
                    (byte)Math.Clamp((int)(sumB / sumW + 0.5), 0, 255),
                    center.A);
            }
        }

        return dst;
    }
}
