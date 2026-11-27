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
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageResizer.Resize(source, 10, (ResizeMode)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageResizer.Resize(source, 10, 10, (ResizeMode)999));
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    [InlineData(ResizeMode.Area)]
    public void Resize_AllModes_PreserveSolidColorAndAlpha_AcrossScales(ResizeMode mode)
    {
        var color = new PixelData(42, 128, 210, 190);
        var source = TestImageFactory.CreateSolid(40, 30, color);

        // Downscale
        var down = ImageResizer.Resize(source, 17, 11, mode);
        Assert.Equal(17, down.Width);
        Assert.Equal(11, down.Height);
        Assert.All(down.Pixels, p => Assert.Equal(color, p));

        // Upscale (exercises parallel path > 65,536 pixels)
        var up = ImageResizer.Resize(source, 300, 250, mode);
        Assert.Equal(300, up.Width);
        Assert.Equal(250, up.Height);
        Assert.All(up.Pixels, p => Assert.Equal(color, p));
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    [InlineData(ResizeMode.Area)]
    public void Resize_AllModes_HandleEdge1x1Images(ResizeMode mode)
    {
        var color = new PixelData(77, 88, 99, 123);
        var single = TestImageFactory.CreateSolid(1, 1, color);

        var upscaled = single.Resize(5, 3, mode);
        Assert.Equal(5, upscaled.Width);
        Assert.Equal(3, upscaled.Height);
        Assert.All(upscaled.Pixels, p => Assert.Equal(color, p));

        var backTo1x1 = upscaled.Resize(1, 1, mode);
        Assert.Equal(1, backTo1x1.Width);
        Assert.Equal(1, backTo1x1.Height);
        Assert.Equal(color, backTo1x1.Pixels[0]);
    }

    [Fact]
    public void Resize_Area_DownscalesCheckerboardToAverage()
    {
        var pixels = new PixelData[16];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                byte v = ((x + y) & 1) == 0 ? (byte)0 : (byte)200;
                pixels[y * 4 + x] = new PixelData(v, v, v, 255);
            }
        }

        var source = new ImageBuffer(4, 4, pixels);
        var resized = source.Resize(2, 2, ResizeMode.Area);

        Assert.All(resized.Pixels, p =>
        {
            Assert.InRange(p.R, 99, 101);
            Assert.Equal(255, p.A);
        });
    }

    [Fact]
    public void Resize_Bilinear_UpscaleHorizontalGradient_IsMonotonic()
    {
        var pixels = new PixelData[8];
        for (int x = 0; x < 8; x++)
        {
            byte v = (byte)(x * 32);
            pixels[x] = new PixelData(v, v, v, 255);
        }

        var source = new ImageBuffer(8, 1, pixels);
        var resized = source.Resize(64, 1, ResizeMode.Bilinear);

        for (int x = 1; x < resized.Width; x++)
            Assert.True(resized.Pixels[x].R >= resized.Pixels[x - 1].R);
    }
}
