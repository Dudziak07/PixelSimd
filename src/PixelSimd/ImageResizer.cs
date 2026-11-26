using System.Buffers;
using System.Runtime.InteropServices;

namespace PixelSimd;

/// <summary>
/// Provides nearest-neighbor image resizing using pooled index maps and uninitialized destination buffers.
/// </summary>
public static class ImageResizer
{
    private const double AspectRatioCorrection = 0.5;

    /// <summary>
    /// Resizes <paramref name="source"/> to <paramref name="newWidth"/>, computing height with a 0.5 character aspect-ratio correction factor.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(newWidth, 1);

        if (source.Width == 0 || source.Height == 0)
            return source;

        double aspectRatio = (double)source.Height / source.Width;
        int newHeight = Math.Max(1, (int)(newWidth * aspectRatio * AspectRatioCorrection));

        return ResizeCore(source, newWidth, newHeight);
    }

    /// <summary>
    /// Resizes <paramref name="source"/> to the specified <paramref name="newWidth"/> and <paramref name="newHeight"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="newHeight">The target height in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth, int newHeight)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(newWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(newHeight, 1);

        if (source.Width == 0 || source.Height == 0)
            return source;

        return ResizeCore(source, newWidth, newHeight);
    }

    private static ImageBuffer ResizeCore(ImageBuffer source, int newWidth, int newHeight)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(newWidth, newHeight);

        ArrayPool<int> pool = ArrayPool<int>.Shared;
        int[] xMap = pool.Rent(newWidth);
        int[] yMap = pool.Rent(newHeight);

        try
        {
            for (int x = 0; x < newWidth; x++)
                xMap[x] = Math.Min((int)Math.Round((double)x / newWidth * source.Width), source.Width - 1);

            for (int y = 0; y < newHeight; y++)
                yMap[y] = Math.Min((int)Math.Round((double)y / newHeight * source.Height), source.Height - 1);

            int srcWidth = source.Width;
            PixelData[] srcPixels = source.Pixels;
            PixelData[] dstPixels = destination.Pixels;
            int totalDestPixels = newWidth * newHeight;

            if (totalDestPixels < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1)
            {
                Span<uint> srcUint = MemoryMarshal.Cast<PixelData, uint>(srcPixels.AsSpan(0, srcWidth * source.Height));
                Span<uint> dstUint = MemoryMarshal.Cast<PixelData, uint>(dstPixels.AsSpan(0, totalDestPixels));

                for (int y = 0; y < newHeight; y++)
                {
                    int sourceRowOffset = yMap[y] * srcWidth;
                    int destRowOffset = y * newWidth;
                    for (int x = 0; x < newWidth; x++)
                        dstUint[destRowOffset + x] = srcUint[sourceRowOffset + xMap[x]];
                }
            }
            else
            {
                Parallel.For(0, newHeight, y =>
                {
                    int sourceRowOffset = yMap[y] * srcWidth;
                    int destRowOffset = y * newWidth;
                    Span<uint> srcUintRow = MemoryMarshal.Cast<PixelData, uint>(srcPixels.AsSpan(sourceRowOffset, srcWidth));
                    Span<uint> dstUintRow = MemoryMarshal.Cast<PixelData, uint>(dstPixels.AsSpan(destRowOffset, newWidth));

                    for (int x = 0; x < newWidth; x++)
                        dstUintRow[x] = srcUintRow[xMap[x]];
                });
            }
        }
        finally
        {
            pool.Return(xMap);
            pool.Return(yMap);
        }

        return destination;
    }
}
