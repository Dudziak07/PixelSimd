using Xunit;

namespace PixelSimd.Tests.TextConverters;

public class AsciiConverterTests
{
    public static TheoryData<AsciiMode, PixelData, char> GetPixelTestCases()
    {
        var data = new TheoryData<AsciiMode, PixelData, char>
        {
            // Black
            { AsciiMode.Binary, new PixelData(0, 0, 0, 255), '#' },
            { AsciiMode.Simple, new PixelData(0, 0, 0, 255), '#' },
            { AsciiMode.Full, new PixelData(0, 0, 0, 255), '$' },

            // White
            { AsciiMode.Binary, new PixelData(255, 255, 255, 255), ' ' },
            { AsciiMode.Simple, new PixelData(255, 255, 255, 255), ' ' },
            { AsciiMode.Full, new PixelData(255, 255, 255, 255), ' ' },

            // Mid-Gray
            { AsciiMode.Binary, new PixelData(128, 128, 128, 255), '#' },
            { AsciiMode.Simple, new PixelData(128, 128, 128, 255), '+' },
            { AsciiMode.Full, new PixelData(128, 128, 128, 255), 'r' }
        };

        return data;
    }

    [Theory]
    [MemberData(nameof(GetPixelTestCases))]
    public void Convert_WithPixel_ReturnsCorrectChar(AsciiMode mode, PixelData pixel, char expectedChar)
    {
        // Arrange
        var converter = new AsciiConverter
        {
            AsciiMode = mode,
            BlockSize = 1
        };
        var imageBuffer = new ImageBuffer(1, 1, [pixel]);
        var expected = expectedChar + Environment.NewLine;

        // Act
        var result = converter.Convert(imageBuffer);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(AsciiMode.Binary, 0, ' ')]
    [InlineData(AsciiMode.Binary, 255, '#')]
    [InlineData(AsciiMode.Simple, 0, ' ')]
    [InlineData(AsciiMode.Simple, 255, '#')]
    [InlineData(AsciiMode.Full, 0, ' ')]
    [InlineData(AsciiMode.Full, 255, '$')]
    public void Convert_InvertTrue_FlipsDarkAndLightCharacters(AsciiMode mode, byte level, char expectedChar)
    {
        var buffer = new ImageBuffer(1, 1, [new PixelData(level, level, level, 255)]);
        string result = buffer.ToAscii(mode, blockSize: 1, invert: true);
        Assert.Equal(expectedChar + Environment.NewLine, result);
    }

    [Fact]
    public void Convert_BlockSizeGreaterThanOne_AveragesFullBlockInsteadOfPointSampling()
    {
        // 4x4 checkerboard of 0 and 255: average luminance is ~128 -> '+' in Simple ramp
        var pixels = new PixelData[16];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                byte v = ((x + y) & 1) == 0 ? (byte)0 : (byte)255;
                pixels[y * 4 + x] = new PixelData(v, v, v, 255);
            }
        }

        var buffer = new ImageBuffer(4, 4, pixels);
        var converter = new AsciiConverter
        {
            AsciiMode = AsciiMode.Simple,
            BlockSize = 2,
            FontAspectRatio = 1.0
        };

        string result = converter.Convert(buffer);
        string[] lines = result.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Equal("**", line));
    }

    [Fact]
    public void FontAspectRatio_ClampsToValidRange()
    {
        var converter = new AsciiConverter();
        Assert.Equal(0.47, converter.FontAspectRatio);

        converter.FontAspectRatio = 0.01;
        Assert.Equal(0.1, converter.FontAspectRatio);

        converter.FontAspectRatio = 10.0;
        Assert.Equal(4.0, converter.FontAspectRatio);

        converter.FontAspectRatio = double.NaN;
        Assert.Equal(0.47, converter.FontAspectRatio);
    }

    [Fact]
    public void Convert_ExtremeBlockCount_DoesNotOverflowAccumulator()
    {
        // 3000 x 3000 white image with BlockSize = 3000 -> 9,000,000 pixels per block (> int.MaxValue / 255)
        var buffer = ImageBuffer.CreateUninitialized(3000, 3000);
        buffer.AsSpan().Fill(new PixelData(255, 255, 255, 255));

        var converter = new AsciiConverter
        {
            AsciiMode = AsciiMode.Simple,
            BlockSize = 3000,
            FontAspectRatio = 1.0
        };

        string result = converter.Convert(buffer);
        Assert.Equal(" " + Environment.NewLine, result);

        converter.Invert = true;
        string inverted = converter.Convert(buffer);
        Assert.Equal("#" + Environment.NewLine, inverted);
    }
}
