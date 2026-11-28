using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace PixelSimd;

/// <summary>
/// Converts an <see cref="ImageBuffer"/> into a multi-line ASCII art string.
/// </summary>
public sealed class AsciiConverter : IImageToTextConverter
{
    private const double DefaultFontAspectRatio = 0.47;

    private static readonly char[] BinaryLut = BuildCharLut(AsciiCharacterRamps.Binary);
    private static readonly char[] SimpleLut = BuildCharLut(AsciiCharacterRamps.Simple);
    private static readonly char[] FullLut = BuildCharLut(AsciiCharacterRamps.Full);

    private double _fontAspectRatio = DefaultFontAspectRatio;

    /// <summary>
    /// Gets or sets the character ramp mode. Defaults to <see cref="AsciiMode.Simple"/>.
    /// </summary>
    public AsciiMode AsciiMode { get; set; } = AsciiMode.Simple;

    /// <summary>
    /// Gets or sets the pixel sampling step size per character. Defaults to 2.
    /// </summary>
    public int BlockSize { get; set; } = 2;

    /// <summary>
    /// Gets or sets whether luminance is inverted so bright pixels map to dense characters (useful on dark backgrounds).
    /// Defaults to <see langword="false"/>.
    /// </summary>
    public bool Invert { get; set; }

    /// <summary>
    /// Gets or sets the character cell height-to-width aspect ratio correction factor, clamped to [0.1, 4.0] (NaN maps to 0.47).
    /// Set to 1.0 if the image was already aspect-corrected. Defaults to 0.47.
    /// </summary>
    public double FontAspectRatio
    {
        get => _fontAspectRatio;
        set => _fontAspectRatio = double.IsNaN(value) ? DefaultFontAspectRatio : Math.Clamp(value, 0.1, 4.0);
    }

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
        int heightInBlocks = (int)Math.Ceiling(widthInBlocks * aspectRatio * _fontAspectRatio);

        if (widthInBlocks == 0 || heightInBlocks == 0)
            return string.Empty;

        string nl = Environment.NewLine;
        int nlLen = nl.Length;
        int lineLength = widthInBlocks + nlLen;
        int totalChars = heightInBlocks * lineLength;
        double rowStep = (double)buffer.Height / heightInBlocks;
        bool invert = Invert;

        char[] charBuffer = ArrayPool<char>.Shared.Rent(totalChars);

        try
        {
            PixelData[] pixels = buffer.Pixels;
            int imgWidth = buffer.Width;
            int imgHeight = buffer.Height;

            if (heightInBlocks < 64 || Environment.ProcessorCount <= 1)
            {
                for (int y = 0; y < heightInBlocks; y++)
                    FillRow(y, charBuffer, y * lineLength, widthInBlocks, validBlockSize, rowStep, nl, nlLen, pixels, imgWidth, imgHeight, charLut, invert);
            }
            else
            {
                int bandCount = Math.Clamp(heightInBlocks / 16, 1, Environment.ProcessorCount);
                int rowsPerBand = heightInBlocks / bandCount;
                int remainder = heightInBlocks % bandCount;

                Parallel.For(0, bandCount, b =>
                {
                    int yStart = b * rowsPerBand + Math.Min(b, remainder);
                    int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
                    for (int y = yStart; y < yEnd; y++)
                        FillRow(y, charBuffer, y * lineLength, widthInBlocks, validBlockSize, rowStep, nl, nlLen, pixels, imgWidth, imgHeight, charLut, invert);
                });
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

    [SkipLocalsInit]
    private static void FillRow(
        int y,
        char[] charBuffer,
        int destOffset,
        int widthInBlocks,
        int validBlockSize,
        double rowStep,
        string nl,
        int nlLen,
        PixelData[] pixels,
        int imgWidth,
        int imgHeight,
        char[] charLut,
        bool invert)
    {
        int srcY0 = Math.Min((int)(y * rowStep), imgHeight - 1);
        int srcY1 = Math.Clamp((int)Math.Ceiling((y + 1) * rowStep), srcY0 + 1, imgHeight);
        int blockRows = srcY1 - srcY0;

        ref PixelData pxRef = ref MemoryMarshal.GetArrayDataReference(pixels);
        ref char dstRef = ref MemoryMarshal.GetArrayDataReference(charBuffer);
        ref char lutRef = ref MemoryMarshal.GetArrayDataReference(charLut);

        if (blockRows == 1 && validBlockSize == 1)
        {
            int rowOffset = srcY0 * imgWidth;
            for (int x = 0; x < widthInBlocks; x++)
            {
                int gray = ColorCalculator.ToGrayscale(Unsafe.Add(ref pxRef, rowOffset + x));
                if (invert)
                    gray = 255 - gray;
                Unsafe.Add(ref dstRef, destOffset + x) = Unsafe.Add(ref lutRef, gray);
            }
        }
        else
        {
            long count = (long)blockRows * validBlockSize;
            long halfCount = count >> 1;
            int x = 0;

            if (BitConverter.IsLittleEndian && (validBlockSize is 1 or 2 or 4))
            {
                ref uint uintPxRef = ref Unsafe.As<PixelData, uint>(ref pxRef);

                if (Vector512.IsHardwareAccelerated)
                {
                    int blocksPerVec = 16 / validBlockSize;
                    if (widthInBlocks - x >= blocksPerVec)
                    {
                        var cMask = Vector512.Create(0xFFu);
                        var wR = Vector512.Create(9798u);
                        var wG = Vector512.Create(19235u);
                        var wB = Vector512.Create(3736u);
                        Span<uint> accBuf = stackalloc uint[16];
                        ref uint accRef = ref MemoryMarshal.GetReference(accBuf);
                        int simdEnd = widthInBlocks - blocksPerVec;

                        for (; x <= simdEnd; x += blocksPerVec)
                        {
                            int sourceX = x * validBlockSize;
                            Vector512<uint> sumVec = Vector512<uint>.Zero;

                            for (int sy = srcY0; sy < srcY1; sy++)
                            {
                                Vector512<uint> px = Vector512.LoadUnsafe(ref uintPxRef, (nuint)(sy * imgWidth + sourceX));
                                Vector512<uint> r = px & cMask;
                                Vector512<uint> g = (px >> 8) & cMask;
                                Vector512<uint> b = (px >> 16) & cMask;
                                sumVec += (r * wR + g * wG + b * wB) >> 15;
                            }

                            sumVec.StoreUnsafe(ref accRef);
                            EmitBlocks(ref accRef, 16, validBlockSize, (int)count, (int)halfCount, invert, ref lutRef, ref dstRef, destOffset + x);
                        }
                    }
                }

                if (Vector256.IsHardwareAccelerated)
                {
                    int blocksPerVec = 8 / validBlockSize;
                    if (widthInBlocks - x >= blocksPerVec)
                    {
                        var cMask = Vector256.Create(0xFFu);
                        var wR = Vector256.Create(9798u);
                        var wG = Vector256.Create(19235u);
                        var wB = Vector256.Create(3736u);
                        Span<uint> accBuf = stackalloc uint[8];
                        ref uint accRef = ref MemoryMarshal.GetReference(accBuf);
                        int simdEnd = widthInBlocks - blocksPerVec;

                        for (; x <= simdEnd; x += blocksPerVec)
                        {
                            int sourceX = x * validBlockSize;
                            Vector256<uint> sumVec = Vector256<uint>.Zero;

                            for (int sy = srcY0; sy < srcY1; sy++)
                            {
                                Vector256<uint> px = Vector256.LoadUnsafe(ref uintPxRef, (nuint)(sy * imgWidth + sourceX));
                                Vector256<uint> r = px & cMask;
                                Vector256<uint> g = (px >> 8) & cMask;
                                Vector256<uint> b = (px >> 16) & cMask;
                                sumVec += (r * wR + g * wG + b * wB) >> 15;
                            }

                            sumVec.StoreUnsafe(ref accRef);
                            EmitBlocks(ref accRef, 8, validBlockSize, (int)count, (int)halfCount, invert, ref lutRef, ref dstRef, destOffset + x);
                        }
                    }
                }
            }

            int tailSourceX = x * validBlockSize;
            for (; x < widthInBlocks; x++)
            {
                long sum = 0;
                for (int sy = srcY0; sy < srcY1; sy++)
                {
                    int rowBase = sy * imgWidth + tailSourceX;
                    for (int sx = 0; sx < validBlockSize; sx++)
                    {
                        PixelData p = Unsafe.Add(ref pxRef, rowBase + sx);
                        sum += (9798 * p.R + 19235 * p.G + 3736 * p.B) >> 15;
                    }
                }

                int gray = (int)((sum + halfCount) / count);
                if (invert)
                    gray = 255 - gray;
                Unsafe.Add(ref dstRef, destOffset + x) = Unsafe.Add(ref lutRef, gray);
                tailSourceX += validBlockSize;
            }
        }

        for (int k = 0; k < nlLen; k++)
            Unsafe.Add(ref dstRef, destOffset + widthInBlocks + k) = nl[k];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitBlocks(
        ref uint accRef,
        int laneCount,
        int validBlockSize,
        int count,
        int halfCount,
        bool invert,
        ref char lutRef,
        ref char dstRef,
        int dstBase)
    {
        if (validBlockSize == 1)
        {
            for (int i = 0; i < laneCount; i++)
            {
                int gray = (int)((Unsafe.Add(ref accRef, i) + (uint)halfCount) / (uint)count);
                if (invert) gray = 255 - gray;
                Unsafe.Add(ref dstRef, dstBase + i) = Unsafe.Add(ref lutRef, gray);
            }
        }
        else if (validBlockSize == 2)
        {
            int blocks = laneCount >> 1;
            for (int i = 0; i < blocks; i++)
            {
                uint sum = Unsafe.Add(ref accRef, i * 2) + Unsafe.Add(ref accRef, i * 2 + 1);
                int gray = (int)((sum + (uint)halfCount) / (uint)count);
                if (invert) gray = 255 - gray;
                Unsafe.Add(ref dstRef, dstBase + i) = Unsafe.Add(ref lutRef, gray);
            }
        }
        else
        {
            int blocks = laneCount >> 2;
            for (int i = 0; i < blocks; i++)
            {
                int b = i * 4;
                uint sum = Unsafe.Add(ref accRef, b)
                         + Unsafe.Add(ref accRef, b + 1)
                         + Unsafe.Add(ref accRef, b + 2)
                         + Unsafe.Add(ref accRef, b + 3);
                int gray = (int)((sum + (uint)halfCount) / (uint)count);
                if (invert) gray = 255 - gray;
                Unsafe.Add(ref dstRef, dstBase + i) = Unsafe.Add(ref lutRef, gray);
            }
        }
    }
}
