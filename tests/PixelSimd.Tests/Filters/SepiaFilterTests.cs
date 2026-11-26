using PixelSimd.Filters;
using Xunit;

namespace PixelSimd.Tests.Filters;

public class SepiaFilterTests
{
    [Fact]
    public void Apply_OnMidGrayPixel_ReturnsCorrectSepiaValues()
    {
        // Arrange
        var filter = new SepiaFilter();
        var grayPixel = new PixelData(100, 100, 100, 255);
        var image = new ImageBuffer(1, 1, [grayPixel]);

        // Act
        filter.Apply(image);

        // Assert
        var resultPixel = image.Pixels[0];

        Assert.Equal(135, resultPixel.R); // 0.393*R + 0.769*G + 0.189*B = 135
        Assert.Equal(120, resultPixel.G); // 0.349*R + 0.686*G + 0.168*B = 120
        Assert.Equal(93, resultPixel.B); // 0.272*R + 0.534*G + 0.131*B = 93
        Assert.Equal(255, resultPixel.A);
    }
}
