using System.Buffers;

namespace PixelSimd;

/// <summary>
/// Converts an <see cref="ImageBuffer"/> into a multi-line ASCII art string.
/// </summary>
public sealed class AsciiConverter : IImageToTextConverter
{
    private const double FontAspectRatio = 0.47;

    private static readonly char[] BinaryLut = BuildCharLut(AsciiCharacterRamps.Binary);
    private static readonly char[] SimpleLut = BuildCharLut(AsciiCharacterRamps.Simple);
    private static readonly char[] FullLut = BuildCharLut(AsciiCharacterRamps.Full);

    /// <summary>
    /// Gets or sets the character ramp mode. Defaults to <see cref="AsciiMode.Simple"/>.
    /// </summary>
    public AsciiMode AsciiMode { get; set; } = AsciiMode.Simple;

    /// <summary>
    /// Gets or sets the pixel sampling step size per character. Defaults to 2.
    /// </summary>
    public int BlockSize { get; set; } = 2;

    private static char[] BuildCharLut(string asciiChars)
    {
        char[] lut = new char[256];
        int maxCharIndex = asciiChars.Length - 1;
        for (int g = 0; g < 256; g++)
        {
            int index = (int)Math.Round(g / 255.0 * maxCharIndex);
            lut[g] = asciiChars[index];
        }
        return lut;
    }

    /// <inheritdoc />
    public string Convert(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (buffer.Width == 0 || buffer.Height == 0)
            return string.Empty;

        char[] charLut = AsciiMode switch
        {
            AsciiMode.Binary => BinaryLut,
            AsciiMode.Simple => SimpleLut,
            AsciiMode.Full => FullLut,
            _ => SimpleLut
        };

        int validBlockSize = Math.Max(1, BlockSize);
        int widthInBlocks = buffer.Width / validBlockSize;
        double aspectRatio = (double)buffer.Height / buffer.Width;
        int heightInBlocks = (int)Math.Ceiling(widthInBlocks * aspectRatio * FontAspectRatio);

        if (widthInBlocks == 0 || heightInBlocks == 0)
            return string.Empty;

        string nl = Environment.NewLine;
        int nlLen = nl.Length;
        int lineLength = widthInBlocks + nlLen;
        int totalChars = heightInBlocks * lineLength;

        char[] charBuffer = ArrayPool<char>.Shared.Rent(totalChars);

        try
        {
            PixelData[] pixels = buffer.Pixels;
            int imgWidth = buffer.Width;
            int imgHeight = buffer.Height;

            if (heightInBlocks < 64 || Environment.ProcessorCount <= 1)
            {
                for (int y = 0; y < heightInBlocks; y++)
                    FillRow(y, charBuffer, y * lineLength, widthInBlocks, validBlockSize, nl, nlLen, pixels, imgWidth, imgHeight, charLut);
            }
            else
            {
                Parallel.For(0, heightInBlocks, y =>
                    FillRow(y, charBuffer, y * lineLength, widthInBlocks, validBlockSize, nl, nlLen, pixels, imgWidth, imgHeight, charLut));
            }

            return new string(charBuffer, 0, totalChars);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(charBuffer);
        }
    }

    /// <inheritdoc />
    public string Convert(ImageBuffer buffer, int blockSize)
    {
        BlockSize = blockSize;
        return Convert(buffer);
    }

    private static void FillRow(
        int y,
        char[] charBuffer,
        int destOffset,
        int widthInBlocks,
        int validBlockSize,
        string nl,
        int nlLen,
        PixelData[] pixels,
        int imgWidth,
        int imgHeight,
        char[] charLut)
    {
        int sourceY = (int)(y / FontAspectRatio * validBlockSize);
        sourceY = Math.Min(sourceY, imgHeight - 1);
        int rowOffset = sourceY * imgWidth;

        int sourceX = 0;
        int maxSourceX = imgWidth - 1;

        for (int x = 0; x < widthInBlocks; x++)
        {
            int sx = Math.Min(sourceX, maxSourceX);
            PixelData pixel = pixels[rowOffset + sx];
            byte grayValue = ColorCalculator.ToGrayscale(pixel);
            charBuffer[destOffset + x] = charLut[grayValue];
            sourceX += validBlockSize;
        }

        for (int k = 0; k < nlLen; k++)
            charBuffer[destOffset + widthInBlocks + k] = nl[k];
    }
}
