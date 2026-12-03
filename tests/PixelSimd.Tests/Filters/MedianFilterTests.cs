using PixelSimd.Filters;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class MedianFilterTests
{
    [Fact]
    public void Constructor_Default_SetsKernelSize3()
    {
        var filter = new MedianFilter();
        Assert.Equal(3, filter.KernelSize);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(-5, 3)]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    [InlineData(4, 5)]
    [InlineData(5, 5)]
    [InlineData(6, 7)]
    [InlineData(14, 15)]
    [InlineData(30, 31)]
    [InlineData(31, 31)]
    [InlineData(32, 31)]
    [InlineData(100, 31)]
    public void KernelSize_NormalizesAndClampsToOddRange3To31(int input, int expected)
    {
        var viaCtor = new MedianFilter(input);
        Assert.Equal(expected, viaCtor.KernelSize);

        var viaProp = new MedianFilter { KernelSize = input };
        Assert.Equal(expected, viaProp.KernelSize);
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new MedianFilter();
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
        Assert.Throws<ArgumentNullException>(() => ImageBufferExtensions.Median(null!));
    }

    [Theory]
    [InlineData(0, 0, 3)]
    [InlineData(1, 1, 3)]
    [InlineData(2, 2, 3)]
    [InlineData(4, 4, 5)]
    [InlineData(6, 10, 7)]
    public void Apply_TooSmallOrEmptyBuffer_WithPreserveBorder_LeavesPixelsUntouched(int width, int height, int kernelSize)
    {
        PixelData[] pixels = CreateDeterministicPixels(width * height, seed: 123);
        PixelData[] expected = (PixelData[])pixels.Clone();
        var buffer = new ImageBuffer(width, height, pixels);

        new MedianFilter(kernelSize, BorderMode.Preserve).Apply(buffer);

        Assert.Equal(expected, buffer.Pixels);
    }

    [Theory]
    [InlineData(1, 1, 3)]
    [InlineData(2, 2, 3)]
    [InlineData(4, 4, 5)]
    [InlineData(6, 10, 7)]
    public void Apply_SmallBuffer_WithClampAndReflect_MatchesBruteForceReference(int width, int height, int kernelSize)
    {
        PixelData[] source = CreateDeterministicPixels(width * height, seed: 123 + kernelSize);

        foreach (BorderMode mode in new[] { BorderMode.Clamp, BorderMode.Reflect })
        {
            PixelData[] expected = BruteForceMedianReference(source, width, height, kernelSize, mode);
            var buffer = new ImageBuffer(width, height, (PixelData[])source.Clone());

            new MedianFilter(kernelSize, mode).Apply(buffer);

            Assert.Equal(expected, buffer.Pixels);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void Apply_SolidColor_PreservesAllPixels(int kernelSize)
    {
        const int width = 25;
        const int height = 21;
        var color = new PixelData(42, 137, 211, 180);
        PixelData[] pixels = Enumerable.Repeat(color, width * height).ToArray();
        var buffer = new ImageBuffer(width, height, pixels);

        new MedianFilter(kernelSize).Apply(buffer);

        Assert.All(buffer.Pixels, p => Assert.Equal(color, p));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void Apply_SaltAndPepperNoise_RemovesIsolatedImpulses(int kernelSize)
    {
        const int width = 21;
        const int height = 21;
        var bg = new PixelData(100, 150, 200, 255);
        PixelData[] pixels = Enumerable.Repeat(bg, width * height).ToArray();

        // Inject salt and pepper spikes in the center
        int center = (height / 2) * width + (width / 2);
        pixels[center] = new PixelData(255, 255, 255, 255);
        pixels[center - 1] = new PixelData(0, 0, 0, 255);
        pixels[center + width] = new PixelData(255, 0, 255, 255);

        var buffer = new ImageBuffer(width, height, pixels);
        new MedianFilter(kernelSize).Apply(buffer);

        Assert.Equal(bg, buffer.Pixels[center]);
        Assert.Equal(bg, buffer.Pixels[center - 1]);
        Assert.Equal(bg, buffer.Pixels[center + width]);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(15)]
    public void Apply_PreservesAlphaAcrossEntireImage(int kernelSize)
    {
        const int width = 41;
        const int height = 37;
        PixelData[] pixels = CreateDeterministicPixels(width * height, seed: 777 + kernelSize);
        byte[] expectedAlpha = pixels.Select(p => p.A).ToArray();
        var buffer = new ImageBuffer(width, height, pixels);

        new MedianFilter(kernelSize).Apply(buffer);

        for (int i = 0; i < pixels.Length; i++)
            Assert.Equal(expectedAlpha[i], buffer.Pixels[i].A);
    }

    [Theory]
    [InlineData(3, 19, 17)]
    [InlineData(3, 67, 23)]
    [InlineData(5, 23, 19)]
    [InlineData(7, 31, 25)]
    [InlineData(15, 37, 33)]
    [InlineData(3, 300, 250)]   // > 65,536 px (parallel bands + AVX-512/AVX2 + scalar tail)
    [InlineData(5, 280, 260)]   // > 65,536 px (parallel bands + CTMF strip tiling)
    [InlineData(7, 290, 250)]   // > 65,536 px (parallel bands + CTMF strip tiling)
    [InlineData(15, 270, 260)]  // > 65,536 px (parallel bands + CTMF strip tiling)
    public void Apply_MatchesBruteForceReferenceExactly(int kernelSize, int width, int height)
    {
        PixelData[] source = CreateDeterministicPixels(width * height, seed: kernelSize * 1009 + width);

        foreach (BorderMode mode in new[] { BorderMode.Clamp, BorderMode.Reflect, BorderMode.Preserve })
        {
            PixelData[] expected = BruteForceMedianReference(source, width, height, kernelSize, mode);
            var buffer = new ImageBuffer(width, height, (PixelData[])source.Clone());

            new MedianFilter(kernelSize, mode).Apply(buffer);

            Assert.Equal(expected, buffer.Pixels);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    public void Apply_IsDeterministicAcrossRuns(int kernelSize)
    {
        const int width = 280;
        const int height = 260;
        PixelData[] source = CreateDeterministicPixels(width * height, seed: 4242 + kernelSize);

        var buf1 = new ImageBuffer(width, height, (PixelData[])source.Clone());
        var buf2 = new ImageBuffer(width, height, (PixelData[])source.Clone());

        var filter = new MedianFilter(kernelSize);
        filter.Apply(buf1);
        filter.Apply(buf2);

        Assert.Equal(buf1.Pixels, buf2.Pixels);
    }

    [Fact]
    public void MedianExtension_ReturnsSameBufferAndMatchesFilter()
    {
        const int width = 37;
        const int height = 29;
        PixelData[] source = CreateDeterministicPixels(width * height, seed: 99);

        var extBuf = new ImageBuffer(width, height, (PixelData[])source.Clone());
        var clsBuf = new ImageBuffer(width, height, (PixelData[])source.Clone());

        ImageBuffer returned = extBuf.Median(5);
        new MedianFilter(5).Apply(clsBuf);

        Assert.Same(extBuf, returned);
        Assert.Equal(clsBuf.Pixels, extBuf.Pixels);
    }

    private static PixelData[] CreateDeterministicPixels(int count, int seed)
    {
        var rng = new Random(seed);
        var pixels = new PixelData[count];
        for (int i = 0; i < count; i++)
        {
            pixels[i] = new PixelData(
                (byte)rng.Next(256),
                (byte)rng.Next(256),
                (byte)rng.Next(256),
                (byte)rng.Next(256));
        }
        return pixels;
    }

    private static PixelData[] BruteForceMedianReference(PixelData[] src, int width, int height, int kernelSize, BorderMode borderMode)
    {
        var dst = (PixelData[])src.Clone();
        int radius = kernelSize / 2;
        int n = kernelSize * kernelSize;
        int mid = n / 2;

        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return dst;

        int yStart = borderMode == BorderMode.Preserve ? radius : 0;
        int yEnd = borderMode == BorderMode.Preserve ? height - radius : height;
        int xStart = borderMode == BorderMode.Preserve ? radius : 0;
        int xEnd = borderMode == BorderMode.Preserve ? width - radius : width;

        byte[] rWin = new byte[n];
        byte[] gWin = new byte[n];
        byte[] bWin = new byte[n];

        for (int y = yStart; y < yEnd; y++)
        {
            for (int x = xStart; x < xEnd; x++)
            {
                int idx = 0;
                for (int ky = -radius; ky <= radius; ky++)
                {
                    int sy = borderMode == BorderMode.Preserve ? y + ky : TestHelpers.ReferenceFilterOracles.MapCoord(y + ky, height, borderMode);
                    int rowBase = sy * width;
                    for (int kx = -radius; kx <= radius; kx++)
                    {
                        int sx = borderMode == BorderMode.Preserve ? x + kx : TestHelpers.ReferenceFilterOracles.MapCoord(x + kx, width, borderMode);
                        PixelData p = src[rowBase + sx];
                        rWin[idx] = p.R;
                        gWin[idx] = p.G;
                        bWin[idx] = p.B;
                        idx++;
                    }
                }

                Array.Sort(rWin);
                Array.Sort(gWin);
                Array.Sort(bWin);

                int centerIdx = y * width + x;
                dst[centerIdx] = new PixelData(rWin[mid], gWin[mid], bWin[mid], src[centerIdx].A);
            }
        }

        return dst;
    }
}
