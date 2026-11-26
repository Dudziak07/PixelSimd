using System.Runtime.CompilerServices;
using Xunit;

namespace PixelSimd.Tests;

public class ImageBufferTests
{
    [Fact]
    public void PixelData_HasExact4ByteSize()
    {
        Assert.Equal(4, Unsafe.SizeOf<PixelData>());
    }

    [Fact]
    public void CreateUninitialized_AllocatesExpectedDimensions()
    {
        var buffer = ImageBuffer.CreateUninitialized(64, 32);

        Assert.Equal(64, buffer.Width);
        Assert.Equal(32, buffer.Height);
        Assert.Equal(64 * 32, buffer.Pixels.Length);
    }

    [Fact]
    public void Create_AllocatesZeroInitializedPixels()
    {
        var buffer = ImageBuffer.Create(8, 4);

        Assert.Equal(8, buffer.Width);
        Assert.Equal(4, buffer.Height);
        Assert.Equal(32, buffer.Pixels.Length);
        Assert.All(buffer.Pixels, p => Assert.Equal(default, p));
    }

    [Fact]
    public void Create_WithZeroDimensions_ReturnsEmptyBuffer()
    {
        var buffer = ImageBuffer.Create(0, 0);

        Assert.Equal(0, buffer.Width);
        Assert.Equal(0, buffer.Height);
        Assert.Empty(buffer.Pixels);
    }

    [Fact]
    public void Constructor_ThrowsWhenPixelArrayTooSmall()
    {
        Assert.Throws<ArgumentException>(() => new ImageBuffer(10, 10, new PixelData[50]));
    }

    [Fact]
    public void AsSpan_And_AsReadOnlySpan_CoverActivePixels()
    {
        var backing = new PixelData[20];
        var buffer = new ImageBuffer(4, 3, backing);
        var expected = new PixelData(10, 20, 30, 40);

        Span<PixelData> span = buffer.AsSpan();
        Assert.Equal(12, span.Length);
        span[5] = expected;

        ReadOnlySpan<PixelData> roSpan = buffer.AsReadOnlySpan();
        Assert.Equal(12, roSpan.Length);
        Assert.Equal(expected, roSpan[5]);
        Assert.Equal(expected, buffer.Pixels[5]);
    }

    [Fact]
    public void GetRowSpan_ValidRow_ReturnsRowAndMutatesBackingBuffer()
    {
        var buffer = ImageBuffer.Create(5, 3);
        Span<PixelData> row1 = buffer.GetRowSpan(1);

        Assert.Equal(5, row1.Length);
        row1[2] = new PixelData(11, 22, 33, 255);

        Assert.Equal(new PixelData(11, 22, 33, 255), buffer.Pixels[1 * 5 + 2]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(100)]
    public void GetRowSpan_OutOfRange_ThrowsArgumentOutOfRangeException(int row)
    {
        var buffer = ImageBuffer.Create(5, 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.GetRowSpan(row));
    }

    [Fact]
    public void Clone_CreatesDeepCopy()
    {
        var original = ImageBuffer.Create(4, 2);
        original.AsSpan()[0] = new PixelData(100, 150, 200, 255);
        original.AsSpan()[7] = new PixelData(10, 20, 30, 128);

        ImageBuffer clone = original.Clone();

        Assert.NotSame(original, clone);
        Assert.NotSame(original.Pixels, clone.Pixels);
        Assert.Equal(original.Width, clone.Width);
        Assert.Equal(original.Height, clone.Height);
        Assert.Equal(original.Pixels, clone.Pixels);

        clone.AsSpan()[0] = new PixelData(0, 0, 0, 0);
        Assert.Equal(new PixelData(100, 150, 200, 255), original.Pixels[0]);
    }

    [Fact]
    public void Clone_OnEmptyBuffer_ReturnsEmptyClone()
    {
        var empty = ImageBuffer.Create(0, 0);
        ImageBuffer clone = empty.Clone();

        Assert.NotSame(empty, clone);
        Assert.Equal(0, clone.Width);
        Assert.Equal(0, clone.Height);
        Assert.Empty(clone.Pixels);
    }
}
