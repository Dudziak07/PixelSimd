using PixelSimd.Filters.Convolution;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters.Convolution;

public class GaussianBlurFilterTests
{
    [Fact]
    public void Apply_OnImage_AppliesBlurEffect()
    {
        // Arrange
        var filter = new GaussianBlurFilter();
        var pixels = new PixelData[25];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new PixelData(0, 0, 0, 255);
        pixels[12] = new PixelData(255, 255, 255, 255);
        var image = new ImageBuffer(5, 5, pixels);

        // Act
        filter.Apply(image);

        // Assert - center pixel should be blurred
        var centerPixel = image.Pixels[12];
        Assert.True(centerPixel.R > 0 && centerPixel.R < 255);
        Assert.Equal(centerPixel.R, centerPixel.G);
        Assert.Equal(centerPixel.R, centerPixel.B);
    }

    [Fact]
    public void Constructor_SetsDefaultValues()
    {
        // Act
        var filter = new GaussianBlurFilter();

        // Assert
        Assert.Equal(1.4, filter.Sigma);
        Assert.Equal(5, filter.KernelSize);
    }

    [Fact]
    public void Sigma_ClampsToValidRange()
    {
        // Arrange
        var filter = new GaussianBlurFilter();

        // Act & Assert - below minimum
        filter.Sigma = 0.01;
        Assert.Equal(0.1, filter.Sigma);

        // Act & Assert - above maximum
        filter.Sigma = 15.0;
        Assert.Equal(10.0, filter.Sigma);
    }

    [Theory]
    [InlineData(4, 5)]
    [InlineData(6, 7)]
    public void KernelSize_EvenValue_ConvertsToNextOdd(int inputSize, int expectedSize)
    {
        // Arrange
        var filter = new GaussianBlurFilter();

        // Act
        filter.KernelSize = inputSize;

        // Assert
        Assert.Equal(expectedSize, filter.KernelSize);
    }

    [Fact]
    public void Apply_LargerSigma_ProducesMoreBlur()
    {
        // Arrange
        var pixels1 = Enumerable.Repeat(new PixelData(0, 0, 0, 255), 49).ToArray();
        var pixels2 = Enumerable.Repeat(new PixelData(0, 0, 0, 255), 49).ToArray();
        pixels1[24] = pixels2[24] = new PixelData(255, 255, 255, 255);

        var image1 = new ImageBuffer(7, 7, pixels1);
        var image2 = new ImageBuffer(7, 7, pixels2);

        var filterSmallSigma = new GaussianBlurFilter { Sigma = 0.5, KernelSize = 7 };
        var filterLargeSigma = new GaussianBlurFilter { Sigma = 2.0, KernelSize = 7 };

        // Act
        filterSmallSigma.Apply(image1);
        filterLargeSigma.Apply(image2);

        // Assert - larger sigma spreads light more, so center is darker
        Assert.True(image1.Pixels[24].R > image2.Pixels[24].R);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(46, 47)]
    [InlineData(62, 63)]
    [InlineData(63, 63)]
    [InlineData(99, 63)]
    public void KernelSize_ClampsToExpandedRange3To63(int inputSize, int expectedSize)
    {
        var filter = new GaussianBlurFilter { KernelSize = inputSize };
        Assert.Equal(expectedSize, filter.KernelSize);
    }

    [Theory]
    [InlineData(0.1, 3, 0.1)]
    [InlineData(1.4, 11, 1.4)]
    [InlineData(7.5, 47, 7.5)]
    [InlineData(10.0, 61, 10.0)]
    [InlineData(double.NaN, 11, 1.4)]
    public void FromSigma_ComputesExpectedKernelSizeAndSigma(double inputSigma, int expectedKernelSize, double expectedSigma)
    {
        var filter = GaussianBlurFilter.FromSigma(inputSigma);
        Assert.Equal(expectedKernelSize, filter.KernelSize);
        Assert.Equal(expectedSigma, filter.Sigma);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    [InlineData(32, 32)]
    [InlineData(62, 62)]
    [InlineData(63, 63)]
    public void Apply_LargeKernelOnSmallOrExactImage_DoesNotOverflowOrThrow(int width, int height)
    {
        var image = TestImageFactory.CreateNoise(width, height, seed: 123);
        var filter = new GaussianBlurFilter(63, 10.0);

        filter.Apply(image);

        Assert.Equal(width * height, image.Pixels.Length);
    }

    [Theory]
    [InlineData(47, 7.5)]
    [InlineData(63, 10.0)]
    public void Apply_LargeKernel_MatchesExact2DReference(int kernelSize, double sigma)
    {
        const int width = 97;
        const int height = 73;
        var source = TestImageFactory.CreateCheckerboard(width, height, cellSize: 5);
        var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma);

        var actual = TestImageFactory.Clone(source);
        new GaussianBlurFilter(kernelSize, sigma).Apply(actual);

        int offset = kernelSize / 2;
        var metrics = TestImageFactory.Compare(expected, actual, ignoreBorder: true, borderOffset: offset);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Large kernel ({kernelSize}) max delta: {metrics.MaxChannelDelta}");
    }

    [Fact]
    public void Apply_LargeKernelWideImage_MatchesExact2DReferenceAcrossStripBoundary()
    {
        const int width = 1200;
        const int height = 70;
        const int kernelSize = 47;
        const double sigma = 7.5;

        var source = TestImageFactory.CreateNoise(width, height, seed: 911);
        var expected = ReferenceFilterOracles.ReferenceGaussian2D(source, kernelSize, sigma);

        var actual = TestImageFactory.Clone(source);
        GaussianBlurFilter.FromSigma(sigma).Apply(actual);

        int offset = kernelSize / 2;
        var metrics = TestImageFactory.Compare(expected, actual, ignoreBorder: true, borderOffset: offset);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Wide tiled large kernel max delta: {metrics.MaxChannelDelta}");
    }

    [Fact]
    public void Apply_FromSigma_MonotonicallyDecreasesImpulsePeak()
    {
        double[] sigmas = [0.5, 1.4, 3.0, 7.5];
        byte previousCenter = byte.MaxValue;

        foreach (double sigma in sigmas)
        {
            var image = TestImageFactory.CreateSolid(65, 65, new PixelData(0, 0, 0, 255));
            int centerIdx = 32 * 65 + 32;
            image.Pixels[centerIdx] = new PixelData(255, 255, 255, 255);

            GaussianBlurFilter.FromSigma(sigma).Apply(image);
            byte center = image.Pixels[centerIdx].R;
            Assert.True(center < previousCenter, $"Expected center ({center}) < previous ({previousCenter}) for sigma {sigma}");
            previousCenter = center;
        }
    }
}
