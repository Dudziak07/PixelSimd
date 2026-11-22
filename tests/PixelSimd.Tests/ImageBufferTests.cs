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
    public void Constructor_ThrowsWhenPixelArrayTooSmall()
    {
        Assert.Throws<ArgumentException>(() => new ImageBuffer(10, 10, new PixelData[50]));
    }
}
