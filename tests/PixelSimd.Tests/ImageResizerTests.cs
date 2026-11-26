using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests;

public class ImageResizerTests
{
    [Fact]
    public void Resize_WithNewWidthOnly_AppliesAspectRatioCorrection()
    {
        var source = TestImageFactory.CreateGradient(200, 100);
        var resized = ImageResizer.Resize(source, 80);

        Assert.Equal(80, resized.Width);
        // 80 * (100 / 200.0) * 0.5 = 20
        Assert.Equal(20, resized.Height);
        Assert.Equal(80 * 20, resized.Pixels.Length);
    }

    [Fact]
    public void Resize_WithExplicitWidthAndHeight_ProducesExactDimensions()
    {
        var source = TestImageFactory.CreateGradient(64, 48);
        var resized = ImageResizer.Resize(source, 120, 90);

        Assert.Equal(120, resized.Width);
        Assert.Equal(90, resized.Height);
        Assert.Equal(120 * 90, resized.Pixels.Length);
    }

    [Fact]
    public void Resize_SolidColor_PreservesColorAcrossAllPixels()
    {
        var color = new PixelData(42, 128, 210, 190);
        var source = TestImageFactory.CreateSolid(32, 32, color);

        var resized = ImageResizer.Resize(source, 300, 250); // Exercises parallel path (> 65,536 pixels)

        Assert.Equal(300, resized.Width);
        Assert.Equal(250, resized.Height);
        Assert.All(resized.Pixels, p => Assert.Equal(color, p));
    }

    [Fact]
    public void Resize_EmptySource_ReturnsSameInstance()
    {
        var empty = ImageBuffer.Create(0, 0);

        Assert.Same(empty, ImageResizer.Resize(empty, 50));
        Assert.Same(empty, ImageResizer.Resize(empty, 50, 50));
    }

    [Fact]
    public void Resize_InvalidArguments_Throw()
    {
        var source = ImageBuffer.Create(10, 10);

        Assert.Throws<ArgumentNullException>(() => ImageResizer.Resize(null!, 10));
        Assert.Throws<ArgumentNullException>(() => ImageResizer.Resize(null!, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageResizer.Resize(source, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageResizer.Resize(source, 0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageResizer.Resize(source, 10, 0));
    }
}
