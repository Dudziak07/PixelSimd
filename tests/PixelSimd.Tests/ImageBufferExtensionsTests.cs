using PixelSimd.Filters;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests;

public class ImageBufferExtensionsTests
{
    [Fact]
    public void Apply_SingleFilter_ReturnsSameBufferAndAppliesInPlace()
    {
        var buffer = TestImageFactory.CreateSolid(4, 4, new PixelData(10, 20, 30, 255));

        ImageBuffer returned = buffer.Apply(new NegativeFilter());

        Assert.Same(buffer, returned);
        Assert.All(buffer.Pixels, p => Assert.Equal(new PixelData(245, 235, 225, 255), p));
    }

    [Fact]
    public void Apply_ParamsFilters_AppliesInOrderAndReturnsSameBuffer()
    {
        var buffer = TestImageFactory.CreateSolid(4, 4, new PixelData(100, 150, 200, 255));

        ImageBuffer returned = buffer.Apply(
            new GrayscaleFilter(),
            new NegativeFilter());

        Assert.Same(buffer, returned);
        byte gray = ColorCalculator.ToGrayscale(new PixelData(100, 150, 200, 255));
        byte inv = (byte)(255 - gray);
        Assert.All(buffer.Pixels, p => Assert.Equal(new PixelData(inv, inv, inv, 255), p));
    }

    [Fact]
    public void FluentPipeline_ChainedFiltersResizeAndToAscii_WorksEndToEnd()
    {
        var buffer = TestImageFactory.CreateGradient(32, 16);

        string ascii = buffer
            .Grayscale()
            .BrightnessContrast(brightness: 10, contrast: 1.1)
            .BoxBlur()
            .Resize(16, 8)
            .ToAscii(AsciiMode.Simple, blockSize: 2);

        Assert.NotEmpty(ascii);
        string[] lines = ascii.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Equal(8, line.Length));
    }

    [Fact]
    public void FluentResize_WithSingleWidth_PreservesAspectRatioCorrection()
    {
        var buffer = TestImageFactory.CreateGradient(100, 50);

        ImageBuffer resized = buffer.Resize(40);

        Assert.Equal(40, resized.Width);
        Assert.Equal(10, resized.Height);
    }

    [Fact]
    public void ExtensionMethods_NullBuffer_ThrowsArgumentNullException()
    {
        ImageBuffer nullBuffer = null!;

        Assert.Throws<ArgumentNullException>(() => nullBuffer.Apply(new NegativeFilter()));
        Assert.Throws<ArgumentNullException>(() => nullBuffer.Apply(new NegativeFilter(), new GrayscaleFilter()));
        Assert.Throws<ArgumentNullException>(() => nullBuffer.Negative());
        Assert.Throws<ArgumentNullException>(() => nullBuffer.Gamma());
        Assert.Throws<ArgumentNullException>(() => nullBuffer.Resize(10));
        Assert.Throws<ArgumentNullException>(() => nullBuffer.Resize(10, 10));
        Assert.Throws<ArgumentNullException>(() => nullBuffer.ToAscii());
    }
}
