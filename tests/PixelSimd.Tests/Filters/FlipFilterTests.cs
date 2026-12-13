using PixelSimd.Filters;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class FlipFilterTests
{
    public static TheoryData<int, int> OddAndSimdTailDimensions => new()
    {
        { 1, 1 },
        { 2, 1 },
        { 3, 1 },
        { 7, 1 },
        { 15, 1 },
        { 16, 1 },
        { 17, 1 },
        { 31, 1 },
        { 32, 1 },
        { 33, 1 },
        { 63, 1 },
        { 64, 1 },
        { 65, 1 },
        { 1, 5 },
        { 2, 3 },
        { 3, 4 },
        { 7, 5 },
        { 15, 7 },
        { 16, 6 },
        { 17, 9 },
        { 31, 7 },
        { 32, 8 },
        { 33, 11 },
        { 63, 5 },
        { 64, 4 },
        { 65, 9 },
        { 300, 17 }
    };

    public static TheoryData<int, int> ParallelDimensions => new()
    {
        { 300, 261 },
        { 257, 259 },
        { 70_001, 1 },
        { 70_000, 2 },
        { 3, 25_001 }
    };

    [Fact]
    public void ConstructorAndProperties_DefaultAndValidation()
    {
        var filter = new FlipFilter();
        Assert.Equal(FlipMode.Horizontal, filter.Mode);

        filter.Mode = FlipMode.Vertical;
        Assert.Equal(FlipMode.Vertical, filter.Mode);

        filter.Mode = FlipMode.Both;
        Assert.Equal(FlipMode.Both, filter.Mode);

        Assert.Throws<ArgumentOutOfRangeException>(() => new FlipFilter((FlipMode)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => filter.Mode = (FlipMode)(-1));
    }

    [Fact]
    public void Apply_NullBuffer_ThrowsArgumentNullException()
    {
        var filter = new FlipFilter();
        Assert.Throws<ArgumentNullException>(() => filter.Apply(null!));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    public void Apply_EmptyBuffer_IsNoOp(int width, int height)
    {
        foreach (FlipMode mode in Enum.GetValues<FlipMode>())
        {
            var buffer = ImageBuffer.Create(width, height);
            new FlipFilter(mode).Apply(buffer);
            Assert.Empty(buffer.Pixels);
        }
    }

    [Theory]
    [MemberData(nameof(OddAndSimdTailDimensions))]
    public void Apply_AllModes_MatchExactScalarOracleAcrossSimdTails(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: width * 31 + height);

        foreach (FlipMode mode in Enum.GetValues<FlipMode>())
        {
            var actual = TestImageFactory.Clone(source);
            var filter = new FlipFilter(mode);
            filter.Apply(actual);

            AssertExpectedFlip(source, actual, mode);

            // Double flip restores exact identity
            filter.Apply(actual);
            Assert.Equal(source.Pixels, actual.Pixels);
        }
    }

    [Theory]
    [MemberData(nameof(ParallelDimensions))]
    public void Apply_AllModes_ParallelPath_MatchExactScalarOracle(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: width ^ height);

        foreach (FlipMode mode in Enum.GetValues<FlipMode>())
        {
            var actual = TestImageFactory.Clone(source);
            new FlipFilter(mode).Apply(actual);
            AssertExpectedFlip(source, actual, mode);
        }
    }

    [Fact]
    public void Apply_HorizontalThenVertical_EqualsBoth()
    {
        var source = TestImageFactory.CreateNoise(65, 37, seed: 777);
        var sequential = TestImageFactory.Clone(source);
        var combined = TestImageFactory.Clone(source);

        new FlipFilter(FlipMode.Horizontal).Apply(sequential);
        new FlipFilter(FlipMode.Vertical).Apply(sequential);
        new FlipFilter(FlipMode.Both).Apply(combined);

        Assert.Equal(combined.Pixels, sequential.Pixels);
    }

    [Theory]
    [InlineData(FlipMode.Horizontal)]
    [InlineData(FlipMode.Vertical)]
    [InlineData(FlipMode.Both)]
    public void Apply_OversizedBackingArray_DoesNotTouchSlackElements(FlipMode mode)
    {
        const int width = 37;
        const int height = 19;
        const int activeCount = width * height;
        var sentinel = new PixelData(123, 45, 67, 89);

        var source = TestImageFactory.CreateNoise(width, height, seed: 222);
        var backing = new PixelData[activeCount + 31];
        source.AsReadOnlySpan().CopyTo(backing.AsSpan(0, activeCount));
        Array.Fill(backing, sentinel, activeCount, 31);

        var buffer = new ImageBuffer(width, height, backing);
        new FlipFilter(mode).Apply(buffer);

        for (int i = activeCount; i < backing.Length; i++)
            Assert.Equal(sentinel, backing[i]);

        var expected = ImageTransformer.Flip(source, mode);
        Assert.Equal(expected.Pixels, backing.AsSpan(0, activeCount).ToArray());
    }

    private static void AssertExpectedFlip(ImageBuffer source, ImageBuffer actual, FlipMode mode)
    {
        Assert.Equal(source.Width, actual.Width);
        Assert.Equal(source.Height, actual.Height);

        int w = source.Width;
        int h = source.Height;

        for (int y = 0; y < h; y++)
        {
            int sy = mode is FlipMode.Vertical or FlipMode.Both ? h - 1 - y : y;
            for (int x = 0; x < w; x++)
            {
                int sx = mode is FlipMode.Horizontal or FlipMode.Both ? w - 1 - x : x;
                PixelData expected = source.Pixels[sy * w + sx];
                PixelData got = actual.Pixels[y * w + x];
                Assert.Equal(expected, got);
            }
        }
    }
}
