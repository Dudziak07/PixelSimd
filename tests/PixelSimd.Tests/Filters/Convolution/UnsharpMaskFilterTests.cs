using PixelSimd.Filters.Convolution;
using Xunit;

namespace PixelSimd.Tests.Filters.Convolution;

public class UnsharpMaskFilterTests
{
    [Fact]
    public void Constructor_SetsDefaultValues()
    {
        var filter = new UnsharpMaskFilter();

        Assert.Equal(1.4, filter.Sigma);
        Assert.Equal(1.0, filter.Amount);
        Assert.Equal(0, filter.Threshold);
        Assert.Equal(11, filter.KernelSize);
    }

    [Fact]
    public void Properties_ClampToValidRangesAndHandleNaN()
    {
        var filter = new UnsharpMaskFilter();

        filter.Sigma = 0.01;
        Assert.Equal(0.1, filter.Sigma);
        Assert.Equal(3, filter.KernelSize);

        filter.Sigma = 20.0;
        Assert.Equal(10.0, filter.Sigma);
        Assert.Equal(61, filter.KernelSize);

        filter.Sigma = double.NaN;
        Assert.Equal(1.4, filter.Sigma);
        Assert.Equal(11, filter.KernelSize);

        filter.Amount = -1.0;
        Assert.Equal(0.0, filter.Amount);

        filter.Amount = 10.0;
        Assert.Equal(5.0, filter.Amount);

        filter.Amount = double.NaN;
        Assert.Equal(1.0, filter.Amount);

        filter.Threshold = -5;
        Assert.Equal(0, filter.Threshold);

        filter.Threshold = 300;
        Assert.Equal(255, filter.Threshold);

        filter.KernelSize = 2;
        Assert.Equal(3, filter.KernelSize);

        filter.KernelSize = 8;
        Assert.Equal(9, filter.KernelSize);

        filter.KernelSize = 100;
        Assert.Equal(63, filter.KernelSize);
    }

    [Fact]
    public void Constructor_ClampsParametersAndComputesKernelSize()
    {
        var filter = new UnsharpMaskFilter(sigma: 0.5, amount: 2.5, threshold: 10);
        Assert.Equal(0.5, filter.Sigma);
        Assert.Equal(2.5, filter.Amount);
        Assert.Equal(10, filter.Threshold);
        Assert.Equal(5, filter.KernelSize);

        var clamped = new UnsharpMaskFilter(sigma: double.NaN, amount: 99.0, threshold: -10);
        Assert.Equal(1.4, clamped.Sigma);
        Assert.Equal(5.0, clamped.Amount);
        Assert.Equal(0, clamped.Threshold);
        Assert.Equal(11, clamped.KernelSize);
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new UnsharpMaskFilter();
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
    }

    [Fact]
    public void Apply_ZeroAmount_IsNoOp()
    {
        var image = CreatePatternImage(32, 32);
        var expected = (PixelData[])image.Pixels.Clone();
        var filter = new UnsharpMaskFilter(sigma: 1.4, amount: 0.0);

        filter.Apply(image);

        Assert.Equal(expected, image.Pixels);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    public void Apply_EmptyOrSmallImage_WithPreserveBorder_LeavesPixelsUnchanged(int width, int height)
    {
        var image = width == 0 || height == 0
            ? new ImageBuffer(width, height, [])
            : CreatePatternImage(width, height);
        var expected = (PixelData[])image.Pixels.Clone();
        var filter = new UnsharpMaskFilter { BorderMode = BorderMode.Preserve };

        filter.Apply(image);

        Assert.Equal(expected, image.Pixels);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    public void Apply_EmptyOrSmallImage_WithDefaultClamp_DoesNotThrowAndPreservesAlpha(int width, int height)
    {
        var image = width == 0 || height == 0
            ? new ImageBuffer(width, height, [])
            : CreatePatternImage(width, height);
        var originalAlphas = image.Pixels.Select(p => p.A).ToArray();

        new UnsharpMaskFilter().Apply(image);

        Assert.Equal(originalAlphas, image.Pixels.Select(p => p.A).ToArray());
    }

    [Fact]
    public void Apply_SolidColor_RemainsUnchanged()
    {
        var pixels = Enumerable.Repeat(new PixelData(120, 85, 200, 173), 32 * 32).ToArray();
        var image = new ImageBuffer(32, 32, pixels);
        var expected = (PixelData[])pixels.Clone();

        new UnsharpMaskFilter(sigma: 1.4, amount: 2.0, threshold: 0).Apply(image);

        Assert.Equal(expected, image.Pixels);
    }

    [Fact]
    public void Apply_PreservesAlphaChannel()
    {
        var image = CreatePatternImage(40, 40);
        var originalAlphas = image.Pixels.Select(p => p.A).ToArray();

        new UnsharpMaskFilter(sigma: 1.0, amount: 1.8, threshold: 0).Apply(image);

        for (int i = 0; i < image.Pixels.Length; i++)
            Assert.Equal(originalAlphas[i], image.Pixels[i].A);
    }

    [Fact]
    public void Apply_HigherAmount_IncreasesEdgeContrastMonotonically()
    {
        var baseImg = CreateStepEdgeImage(32, 32, leftVal: 80, rightVal: 160);
        var lowImg = new ImageBuffer(32, 32, (PixelData[])baseImg.Pixels.Clone());
        var highImg = new ImageBuffer(32, 32, (PixelData[])baseImg.Pixels.Clone());

        new UnsharpMaskFilter(sigma: 1.0, amount: 0.5).Apply(lowImg);
        new UnsharpMaskFilter(sigma: 1.0, amount: 2.0).Apply(highImg);

        // Just to the right of the step edge (x = 16, y = 16), sharpening overshoots upward.
        int edgeRightIdx = 16 * 32 + 16;
        // Just to the left of the step edge (x = 15, y = 16), sharpening undershoots downward.
        int edgeLeftIdx = 16 * 32 + 15;

        Assert.True(lowImg.Pixels[edgeRightIdx].R > baseImg.Pixels[edgeRightIdx].R);
        Assert.True(highImg.Pixels[edgeRightIdx].R > lowImg.Pixels[edgeRightIdx].R);
        Assert.True(lowImg.Pixels[edgeLeftIdx].R < baseImg.Pixels[edgeLeftIdx].R);
        Assert.True(highImg.Pixels[edgeLeftIdx].R < lowImg.Pixels[edgeLeftIdx].R);
    }

    [Fact]
    public void Apply_ThresholdGatesSmallDifferences()
    {
        // Small step (diff <= 4) should be ignored when threshold = 20.
        var subtleImg = CreateStepEdgeImage(32, 32, leftVal: 100, rightVal: 104);
        var expectedSubtle = (PixelData[])subtleImg.Pixels.Clone();
        new UnsharpMaskFilter(sigma: 1.0, amount: 2.0, threshold: 20).Apply(subtleImg);
        Assert.Equal(expectedSubtle, subtleImg.Pixels);

        // Strong step (diff = 100) should still be sharpened when threshold = 20.
        var strongImg = CreateStepEdgeImage(32, 32, leftVal: 80, rightVal: 180);
        var expectedStrong = (PixelData[])strongImg.Pixels.Clone();
        new UnsharpMaskFilter(sigma: 1.0, amount: 2.0, threshold: 20).Apply(strongImg);
        Assert.NotEqual(expectedStrong, strongImg.Pixels);
    }

    [Theory]
    [InlineData(0.8, 1.5, 0)]
    [InlineData(1.4, 1.0, 10)]
    [InlineData(2.0, 2.5, 0)]
    public void Apply_Matches2DReferenceOracleWithinOneLsb(double sigma, double amount, int threshold)
    {
        const int width = 37;
        const int height = 29;
        var actual = CreatePatternImage(width, height);
        var expected = ReferenceUnsharpMask2D(actual, sigma, amount, threshold);

        new UnsharpMaskFilter(sigma, amount, threshold).Apply(actual);

        for (int i = 0; i < actual.Pixels.Length; i++)
        {
            Assert.InRange(Math.Abs(actual.Pixels[i].R - expected.Pixels[i].R), 0, 1);
            Assert.InRange(Math.Abs(actual.Pixels[i].G - expected.Pixels[i].G), 0, 1);
            Assert.InRange(Math.Abs(actual.Pixels[i].B - expected.Pixels[i].B), 0, 1);
            Assert.Equal(expected.Pixels[i].A, actual.Pixels[i].A);
        }
    }

    [Fact]
    public void Apply_LargeKernelAcrossWideStripBoundary_MatchesReferenceOracle()
    {
        const int width = 1200;
        const int height = 70;
        const double sigma = 7.5;
        const double amount = 1.2;
        const int threshold = 5;

        var actual = CreatePatternImage(width, height);
        var expected = ReferenceSeparableUnsharpMask(actual, sigma, amount, threshold);

        new UnsharpMaskFilter(sigma, amount, threshold).Apply(actual);

        for (int i = 0; i < actual.Pixels.Length; i++)
        {
            Assert.InRange(Math.Abs(actual.Pixels[i].R - expected.Pixels[i].R), 0, 1);
            Assert.InRange(Math.Abs(actual.Pixels[i].G - expected.Pixels[i].G), 0, 1);
            Assert.InRange(Math.Abs(actual.Pixels[i].B - expected.Pixels[i].B), 0, 1);
            Assert.Equal(expected.Pixels[i].A, actual.Pixels[i].A);
        }
    }

    [Fact]
    public void Apply_IsDeterministic()
    {
        var image1 = CreatePatternImage(96, 64);
        var image2 = new ImageBuffer(96, 64, (PixelData[])image1.Pixels.Clone());
        var filter = new UnsharpMaskFilter(sigma: 1.8, amount: 1.7, threshold: 4);

        filter.Apply(image1);
        filter.Apply(image2);

        Assert.Equal(image1.Pixels, image2.Pixels);
    }

    [Fact]
    public void ExtensionMethod_UnsharpMask_MatchesFilterAndReturnsSameInstance()
    {
        var image1 = CreatePatternImage(48, 48);
        var image2 = new ImageBuffer(48, 48, (PixelData[])image1.Pixels.Clone());

        var returned = image1.UnsharpMask(sigma: 1.2, amount: 1.5, threshold: 3);
        new UnsharpMaskFilter(sigma: 1.2, amount: 1.5, threshold: 3).Apply(image2);

        Assert.Same(image1, returned);
        Assert.Equal(image2.Pixels, image1.Pixels);
    }

    private static ImageBuffer CreatePatternImage(int width, int height)
    {
        var pixels = new PixelData[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte r = (byte)((x * 17 + y * 31 + (x ^ y) * 7) & 0xFF);
                byte g = (byte)((x * 43 + y * 13 + ((x * y) >> 2)) & 0xFF);
                byte b = (byte)((x * 7 + y * 59 + ((x + y) * 3)) & 0xFF);
                byte a = (byte)((x * 11 + y * 23) & 0xFF);
                pixels[y * width + x] = new PixelData(r, g, b, a);
            }
        }
        return new ImageBuffer(width, height, pixels);
    }

    private static ImageBuffer CreateStepEdgeImage(int width, int height, byte leftVal, byte rightVal)
    {
        var pixels = new PixelData[width * height];
        int mid = width / 2;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte v = x < mid ? leftVal : rightVal;
                pixels[y * width + x] = new PixelData(v, v, v, 255);
            }
        }
        return new ImageBuffer(width, height, pixels);
    }

    private static ImageBuffer ReferenceUnsharpMask2D(ImageBuffer src, double sigma, double amount, int threshold)
    {
        int width = src.Width;
        int height = src.Height;
        int kernelSize = Math.Clamp(2 * (int)Math.Ceiling(3.0 * sigma) + 1, 3, 63);
        int radius = kernelSize / 2;
        var dstPixels = (PixelData[])src.Pixels.Clone();

        double[,] k2d = new double[kernelSize, kernelSize];
        double twoSigma2 = 2.0 * sigma * sigma;
        double sum = 0.0;
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                double v = Math.Exp(-(dx * dx + dy * dy) / twoSigma2);
                k2d[dy + radius, dx + radius] = v;
                sum += v;
            }
        }
        double invSum = 1.0 / sum;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double br = 0, bg = 0, bb = 0;
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int sy = TestHelpers.ReferenceFilterOracles.MapCoord(y + dy, height, BorderMode.Clamp);
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int sx = TestHelpers.ReferenceFilterOracles.MapCoord(x + dx, width, BorderMode.Clamp);
                        double w = k2d[dy + radius, dx + radius] * invSum;
                        PixelData p = src.Pixels[sy * width + sx];
                        br += p.R * w;
                        bg += p.G * w;
                        bb += p.B * w;
                    }
                }

                PixelData orig = src.Pixels[y * width + x];
                double dr = orig.R - br;
                double dg = orig.G - bg;
                double db = orig.B - bb;
                if (threshold > 0)
                {
                    if (Math.Abs(dr) < threshold) dr = 0;
                    if (Math.Abs(dg) < threshold) dg = 0;
                    if (Math.Abs(db) < threshold) db = 0;
                }

                dstPixels[y * width + x] = new PixelData(
                    (byte)Math.Clamp(orig.R + amount * dr, 0.0, 255.0),
                    (byte)Math.Clamp(orig.G + amount * dg, 0.0, 255.0),
                    (byte)Math.Clamp(orig.B + amount * db, 0.0, 255.0),
                    orig.A);
            }
        }

        return new ImageBuffer(width, height, dstPixels);
    }

    private static ImageBuffer ReferenceSeparableUnsharpMask(ImageBuffer src, double sigma, double amount, int threshold)
    {
        int width = src.Width;
        int height = src.Height;
        int kernelSize = Math.Clamp(2 * (int)Math.Ceiling(3.0 * sigma) + 1, 3, 63);
        int radius = kernelSize / 2;
        var k1d = new float[kernelSize];
        double twoSigma2 = 2.0 * sigma * sigma;
        double sum = 0.0;
        for (int i = 0; i < kernelSize; i++)
        {
            int d = i - radius;
            double v = Math.Exp(-(d * d) / twoSigma2);
            sum += v;
        }
        for (int i = 0; i < kernelSize; i++)
        {
            int d = i - radius;
            k1d[i] = (float)(Math.Exp(-(d * d) / twoSigma2) / sum);
        }

        var horiz = new double[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double r = 0, g = 0, b = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sx = TestHelpers.ReferenceFilterOracles.MapCoord(x + k, width, BorderMode.Clamp);
                    double w = k1d[radius + k];
                    PixelData p = src.Pixels[y * width + sx];
                    r += p.R * w;
                    g += p.G * w;
                    b += p.B * w;
                }
                int idx = (y * width + x) * 3;
                horiz[idx] = r;
                horiz[idx + 1] = g;
                horiz[idx + 2] = b;
            }
        }

        var dstPixels = (PixelData[])src.Pixels.Clone();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double br = 0, bg = 0, bb = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sy = TestHelpers.ReferenceFilterOracles.MapCoord(y + k, height, BorderMode.Clamp);
                    double w = k1d[radius + k];
                    int idx = (sy * width + x) * 3;
                    br += horiz[idx] * w;
                    bg += horiz[idx + 1] * w;
                    bb += horiz[idx + 2] * w;
                }

                PixelData orig = src.Pixels[y * width + x];
                double dr = orig.R - br;
                double dg = orig.G - bg;
                double db = orig.B - bb;
                if (threshold > 0)
                {
                    if (Math.Abs(dr) < threshold) dr = 0;
                    if (Math.Abs(dg) < threshold) dg = 0;
                    if (Math.Abs(db) < threshold) db = 0;
                }

                dstPixels[y * width + x] = new PixelData(
                    (byte)Math.Clamp(orig.R + amount * dr, 0.0, 255.0),
                    (byte)Math.Clamp(orig.G + amount * dg, 0.0, 255.0),
                    (byte)Math.Clamp(orig.B + amount * db, 0.0, 255.0),
                    orig.A);
            }
        }

        return new ImageBuffer(width, height, dstPixels);
    }
}
