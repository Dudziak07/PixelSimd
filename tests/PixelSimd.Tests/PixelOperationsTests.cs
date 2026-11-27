using PixelSimd.Filters;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests;

public class PixelOperationsTests
{
    public static TheoryData<int> SpanLengths => [0, 1, 7, 17, 65, 257];

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void ApplyNegative_MatchesOracleAndPreservesAlpha(int length)
    {
        var source = TestImageFactory.CreateNoise(length, 1, seed: 101);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplyNegative(actual);

        for (int i = 0; i < length; i++)
            Assert.Equal(ReferenceFilterOracles.ApplyNegativePixel(source.Pixels[i]), actual[i]);
    }

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void ApplyGrayscale_MatchesOracleWithin1LsbAndPreservesAlpha(int length)
    {
        var source = TestImageFactory.CreateNoise(length, 1, seed: 102);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplyGrayscale(actual);

        for (int i = 0; i < length; i++)
        {
            var expected = ReferenceFilterOracles.ApplyGrayscalePixel(source.Pixels[i]);
            Assert.InRange(Math.Abs(expected.R - actual[i].R), 0, 1);
            Assert.Equal(actual[i].R, actual[i].G);
            Assert.Equal(actual[i].R, actual[i].B);
            Assert.Equal(source.Pixels[i].A, actual[i].A);
        }
    }

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void ApplySepia_MatchesOracleWithin1LsbAndPreservesAlpha(int length)
    {
        var source = TestImageFactory.CreateNoise(length, 1, seed: 103);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplySepia(actual);

        for (int i = 0; i < length; i++)
        {
            var expected = ReferenceFilterOracles.ApplySepiaPixel(source.Pixels[i]);
            Assert.InRange(Math.Abs(expected.R - actual[i].R), 0, 1);
            Assert.InRange(Math.Abs(expected.G - actual[i].G), 0, 1);
            Assert.InRange(Math.Abs(expected.B - actual[i].B), 0, 1);
            Assert.Equal(source.Pixels[i].A, actual[i].A);
        }
    }

    [Theory]
    [InlineData(ChannelSelector.R)]
    [InlineData(ChannelSelector.G)]
    [InlineData(ChannelSelector.B)]
    public void ApplyChannelMask_BySelector_IsolatesChannelAndPreservesAlpha(ChannelSelector selector)
    {
        var source = TestImageFactory.CreateNoise(65, 1, seed: 104);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplyChannelMask(actual, selector);

        for (int i = 0; i < actual.Length; i++)
        {
            var s = source.Pixels[i];
            var a = actual[i];
            Assert.Equal(selector == ChannelSelector.R ? s.R : (byte)0, a.R);
            Assert.Equal(selector == ChannelSelector.G ? s.G : (byte)0, a.G);
            Assert.Equal(selector == ChannelSelector.B ? s.B : (byte)0, a.B);
            Assert.Equal(s.A, a.A);
        }
    }

    [Fact]
    public void ApplyChannelMask_ByMask_AppliesBitwiseAnd()
    {
        PixelData[] pixels = [new(200, 150, 100, 222), new(50, 75, 250, 111)];
        PixelOperations.ApplyChannelMask(pixels, 0xFF00FF00u); // A and G preserved on little-endian

        Assert.Equal(new PixelData(0, 150, 0, 222), pixels[0]);
        Assert.Equal(new PixelData(0, 75, 0, 111), pixels[1]);
    }

    [Theory]
    [InlineData(SwapMode.RB)]
    [InlineData(SwapMode.RG)]
    [InlineData(SwapMode.GB)]
    public void ApplySwapChannels_ByMode_SwapsChannelsAndPreservesAlpha(SwapMode mode)
    {
        var source = TestImageFactory.CreateNoise(65, 1, seed: 105);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplySwapChannels(actual, mode);

        for (int i = 0; i < actual.Length; i++)
        {
            var s = source.Pixels[i];
            var expected = mode switch
            {
                SwapMode.RB => new PixelData(s.B, s.G, s.R, s.A),
                SwapMode.RG => new PixelData(s.G, s.R, s.B, s.A),
                SwapMode.GB => new PixelData(s.R, s.B, s.G, s.A),
                _ => s
            };
            Assert.Equal(expected, actual[i]);
        }
    }

    [Fact]
    public void ApplySwapChannels_ByPattern_ShufflesBytes()
    {
        PixelData[] pixels = [new(10, 20, 30, 255)];
        // Pattern 0x03000201 -> byte0=byte1(G=20), byte1=byte2(B=30), byte2=byte0(R=10), byte3=byte3(A=255)
        PixelOperations.ApplySwapChannels(pixels, 0x03000201u);

        Assert.Equal(new PixelData(20, 30, 10, 255), pixels[0]);
    }

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void ApplyBinaryThreshold_ProducesBlackOrWhiteAndPreservesAlpha(int length)
    {
        const int threshold = 128;
        var source = TestImageFactory.CreateNoise(length, 1, seed: 106);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplyBinaryThreshold(actual, threshold);

        for (int i = 0; i < length; i++)
        {
            var s = source.Pixels[i];
            byte gray = ColorCalculator.ToGrayscale(s);
            byte expected = gray >= threshold ? (byte)255 : (byte)0;
            Assert.Equal(new PixelData(expected, expected, expected, s.A), actual[i]);
        }
    }

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void ApplyLut_MapsRgbChannelsAndPreservesAlpha(int length)
    {
        byte[] lut = new byte[256];
        for (int i = 0; i < 256; i++)
            lut[i] = (byte)(255 - i);

        var source = TestImageFactory.CreateNoise(length, 1, seed: 107);
        PixelData[] actual = (PixelData[])source.Pixels.Clone();

        PixelOperations.ApplyLut(actual, lut);

        for (int i = 0; i < length; i++)
        {
            var s = source.Pixels[i];
            Assert.Equal(new PixelData(lut[s.R], lut[s.G], lut[s.B], s.A), actual[i]);
        }
    }

    [Fact]
    public void ApplyLut_WhenLutTooSmall_ThrowsArgumentException()
    {
        PixelData[] pixels = [new(1, 2, 3, 255)];
        byte[] shortLut = new byte[255];

        Assert.Throws<ArgumentException>(() => PixelOperations.ApplyLut(pixels, shortLut));
    }

    [Fact]
    public void ApplyLut_AllByteValuesAcrossSimdAndTail_IsBitExact()
    {
        byte[] lut = new byte[256];
        for (int i = 0; i < 256; i++)
            lut[i] = (byte)((i * 73 + 41) & 0xFF);

        const int count = 275; // Exercises 16-px AVX-512 VBMI chunks + unrolled/scalar tail and all 0..255 byte values
        var source = new PixelData[count];
        for (int i = 0; i < count; i++)
        {
            byte r = (byte)(i & 0xFF);
            byte g = (byte)((i + 85) & 0xFF);
            byte b = (byte)((255 - (i & 0xFF)) & 0xFF);
            byte a = (byte)((i * 19 + 7) & 0xFF);
            source[i] = new PixelData(r, g, b, a);
        }

        var actual = (PixelData[])source.Clone();
        PixelOperations.ApplyLut(actual, lut);

        for (int i = 0; i < count; i++)
        {
            var s = source[i];
            Assert.Equal(new PixelData(lut[s.R], lut[s.G], lut[s.B], s.A), actual[i]);
        }
    }

    [Theory]
    [MemberData(nameof(SpanLengths))]
    public void AccumulateHistogram_MatchesScalarGrayscaleCounts(int length)
    {
        var source = TestImageFactory.CreateNoise(length, 1, seed: 108);
        int[] expected = new int[256];
        int[] actual = new int[256];

        for (int i = 0; i < length; i++)
            expected[ColorCalculator.ToGrayscale(source.Pixels[i])]++;

        PixelOperations.AccumulateHistogram(source.AsReadOnlySpan(), actual);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AccumulateHistogram_WhenHistogramTooSmall_ThrowsArgumentException()
    {
        PixelData[] pixels = [new(1, 2, 3, 255)];
        int[] shortHist = new int[255];

        Assert.Throws<ArgumentException>(() => PixelOperations.AccumulateHistogram(pixels, shortHist));
    }
}
