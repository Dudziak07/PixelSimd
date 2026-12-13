using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PixelSimd;

/// <summary>
/// Provides SIMD-accelerated image resizing using pooled buffers and uninitialized destination buffers.
/// </summary>
public static class ImageResizer
{
    private const double AspectRatioCorrection = 0.5;
    private const int StripWidth = 512;

    /// <summary>
    /// Resizes <paramref name="source"/> to <paramref name="newWidth"/>, computing height with a 0.5 character aspect-ratio correction factor
    /// using <see cref="ResizeMode.NearestNeighbor"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth) =>
        Resize(source, newWidth, ResizeMode.NearestNeighbor);

    /// <summary>
    /// Resizes <paramref name="source"/> to <paramref name="newWidth"/>, computing height with a 0.5 character aspect-ratio correction factor
    /// using the specified <paramref name="mode"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="mode">The resampling algorithm to use.</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth, ResizeMode mode)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(newWidth, 1);
        ValidateResizeMode(mode);

        if (source.Width == 0 || source.Height == 0)
            return source;

        double aspectRatio = (double)source.Height / source.Width;
        int newHeight = Math.Max(1, (int)(newWidth * aspectRatio * AspectRatioCorrection));

        return ResizeDispatch(source, newWidth, newHeight, mode);
    }

    /// <summary>
    /// Resizes <paramref name="source"/> to the specified <paramref name="newWidth"/> and <paramref name="newHeight"/>
    /// using <see cref="ResizeMode.NearestNeighbor"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="newHeight">The target height in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth, int newHeight) =>
        Resize(source, newWidth, newHeight, ResizeMode.NearestNeighbor);

    /// <summary>
    /// Resizes <paramref name="source"/> to the specified <paramref name="newWidth"/> and <paramref name="newHeight"/>
    /// using the specified <paramref name="mode"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="newHeight">The target height in pixels (must be at least 1).</param>
    /// <param name="mode">The resampling algorithm to use. Defaults to <see cref="ResizeMode.NearestNeighbor"/>.</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(ImageBuffer source, int newWidth, int newHeight, ResizeMode mode = ResizeMode.NearestNeighbor)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(newWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(newHeight, 1);
        ValidateResizeMode(mode);

        if (source.Width == 0 || source.Height == 0)
            return source;

        return ResizeDispatch(source, newWidth, newHeight, mode);
    }

    internal static void ValidateResizeMode(
        ResizeMode mode,
        [CallerArgumentExpression(nameof(mode))] string? paramName = null)
    {
        if ((uint)mode > (uint)ResizeMode.Area)
            throw new ArgumentOutOfRangeException(paramName, mode, "Unsupported resize mode.");
    }

    private static ImageBuffer ResizeDispatch(ImageBuffer source, int newWidth, int newHeight, ResizeMode mode) =>
        mode switch
        {
            ResizeMode.NearestNeighbor => ResizeNearestCore(source, newWidth, newHeight),
            ResizeMode.Bilinear => ResizeBilinearCore(source, newWidth, newHeight),
            ResizeMode.Bicubic => ResizeBicubicCore(source, newWidth, newHeight),
            ResizeMode.Area => ResizeAreaCore(source, newWidth, newHeight),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported resize mode.")
        };

    private static ImageBuffer ResizeNearestCore(ImageBuffer source, int newWidth, int newHeight)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(newWidth, newHeight);

        ArrayPool<int> pool = ArrayPool<int>.Shared;
        int[]? xMap = null;
        int[]? yMap = null;

        try
        {
            xMap = pool.Rent(newWidth);
            yMap = pool.Rent(newHeight);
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
            if (xMap is not null)
                pool.Return(xMap);
            if (yMap is not null)
                pool.Return(yMap);
        }

        return destination;
    }

    private static ImageBuffer ResizeBilinearCore(ImageBuffer source, int newWidth, int newHeight)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(newWidth, newHeight);
        int srcWidth = source.Width;
        int srcHeight = source.Height;

        int[]? xIdx = null;
        float[]? xWt = null;
        int[]? yIdx = null;
        float[]? yWt = null;

        try
        {
            xIdx = ArrayPool<int>.Shared.Rent(newWidth * 2);
            xWt = ArrayPool<float>.Shared.Rent(newWidth * 2);
            yIdx = ArrayPool<int>.Shared.Rent(newHeight * 2);
            yWt = ArrayPool<float>.Shared.Rent(newHeight * 2);
            BuildBilinearAxis(srcWidth, newWidth, xIdx, xWt);
            BuildBilinearAxis(srcHeight, newHeight, yIdx, yWt);

            PixelData[] srcPixels = source.Pixels;
            PixelData[] dstPixels = destination.Pixels;

            int bandCount = ComputeBandCount(newWidth, newHeight);
            if (bandCount == 1)
            {
                ProcessBilinearBand(srcPixels, srcWidth, dstPixels, newWidth, 0, newHeight, xIdx, xWt, yIdx, yWt);
            }
            else
            {
                int rowsPerBand = newHeight / bandCount;
                int remainder = newHeight % bandCount;
                Parallel.For(0, bandCount, b =>
                {
                    int yStart = b * rowsPerBand + Math.Min(b, remainder);
                    int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
                    ProcessBilinearBand(srcPixels, srcWidth, dstPixels, newWidth, yStart, yEnd, xIdx, xWt, yIdx, yWt);
                });
            }
        }
        finally
        {
            if (xIdx is not null) ArrayPool<int>.Shared.Return(xIdx);
            if (xWt is not null) ArrayPool<float>.Shared.Return(xWt);
            if (yIdx is not null) ArrayPool<int>.Shared.Return(yIdx);
            if (yWt is not null) ArrayPool<float>.Shared.Return(yWt);
        }

        return destination;
    }

    private static void ProcessBilinearBand(
        PixelData[] srcPixels,
        int srcWidth,
        PixelData[] dstPixels,
        int newWidth,
        int yStart,
        int yEnd,
        int[] xIdx,
        float[] xWt,
        int[] yIdx,
        float[] yWt)
    {
        int maxStripFloats = Math.Min(StripWidth, newWidth) * 4;
        int stripStride = (maxStripFloats & 255) == 0 ? maxStripFloats + 16 : maxStripFloats;
        float[] rowCache = ArrayPool<float>.Shared.Rent(stripStride * 2);
        try
        {
            for (int xStart = 0; xStart < newWidth; xStart += StripWidth)
            {
                int stripLen = Math.Min(StripWidth, newWidth - xStart);
                int stripFloats = stripLen * 4;
                Span<float> slot0 = rowCache.AsSpan(0, stripFloats);
                Span<float> slot1 = rowCache.AsSpan(stripStride, stripFloats);
                int cachedY0 = -1;
                int cachedY1 = -1;

                for (int y = yStart; y < yEnd; y++)
                {
                    int sy0 = yIdx[y * 2];
                    int sy1 = yIdx[y * 2 + 1];
                    float wy0 = yWt[y * 2];
                    float wy1 = yWt[y * 2 + 1];

                    Span<float> row0 = GetOrComputeBilinearRow(srcPixels, srcWidth, sy0, xStart, stripLen, xIdx, xWt, slot0, slot1, ref cachedY0, ref cachedY1);
                    Span<float> row1 = sy1 == sy0
                        ? row0
                        : GetOrComputeBilinearRow(srcPixels, srcWidth, sy1, xStart, stripLen, xIdx, xWt, slot0, slot1, ref cachedY0, ref cachedY1);

                    Span<PixelData> dstSpan = dstPixels.AsSpan(y * newWidth + xStart, stripLen);
                    BlendVertical2Rows(row0, wy0, row1, wy1, dstSpan, stripLen);
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rowCache);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Span<float> GetOrComputeBilinearRow(
        PixelData[] srcPixels,
        int srcWidth,
        int srcY,
        int xStart,
        int stripLen,
        int[] xIdx,
        float[] xWt,
        Span<float> slot0,
        Span<float> slot1,
        ref int cachedY0,
        ref int cachedY1)
    {
        if ((srcY & 1) == 0)
        {
            if (cachedY0 != srcY)
            {
                HorizontalBilinearStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot0, xStart, stripLen, xIdx, xWt);
                cachedY0 = srcY;
            }
            return slot0;
        }
        else
        {
            if (cachedY1 != srcY)
            {
                HorizontalBilinearStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot1, xStart, stripLen, xIdx, xWt);
                cachedY1 = srcY;
            }
            return slot1;
        }
    }

    private static ImageBuffer ResizeBicubicCore(ImageBuffer source, int newWidth, int newHeight)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(newWidth, newHeight);
        int srcWidth = source.Width;
        int srcHeight = source.Height;

        int[]? xIdx = null;
        float[]? xWt = null;
        int[]? yIdx = null;
        float[]? yWt = null;

        try
        {
            xIdx = ArrayPool<int>.Shared.Rent(newWidth * 4);
            xWt = ArrayPool<float>.Shared.Rent(newWidth * 4);
            yIdx = ArrayPool<int>.Shared.Rent(newHeight * 4);
            yWt = ArrayPool<float>.Shared.Rent(newHeight * 4);
            BuildBicubicAxis(srcWidth, newWidth, xIdx, xWt);
            BuildBicubicAxis(srcHeight, newHeight, yIdx, yWt);

            PixelData[] srcPixels = source.Pixels;
            PixelData[] dstPixels = destination.Pixels;

            int bandCount = ComputeBandCount(newWidth, newHeight);
            if (bandCount == 1)
            {
                ProcessBicubicBand(srcPixels, srcWidth, dstPixels, newWidth, 0, newHeight, xIdx, xWt, yIdx, yWt);
            }
            else
            {
                int rowsPerBand = newHeight / bandCount;
                int remainder = newHeight % bandCount;
                Parallel.For(0, bandCount, b =>
                {
                    int yStart = b * rowsPerBand + Math.Min(b, remainder);
                    int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
                    ProcessBicubicBand(srcPixels, srcWidth, dstPixels, newWidth, yStart, yEnd, xIdx, xWt, yIdx, yWt);
                });
            }
        }
        finally
        {
            if (xIdx is not null) ArrayPool<int>.Shared.Return(xIdx);
            if (xWt is not null) ArrayPool<float>.Shared.Return(xWt);
            if (yIdx is not null) ArrayPool<int>.Shared.Return(yIdx);
            if (yWt is not null) ArrayPool<float>.Shared.Return(yWt);
        }

        return destination;
    }

    private static void ProcessBicubicBand(
        PixelData[] srcPixels,
        int srcWidth,
        PixelData[] dstPixels,
        int newWidth,
        int yStart,
        int yEnd,
        int[] xIdx,
        float[] xWt,
        int[] yIdx,
        float[] yWt)
    {
        int maxStripFloats = Math.Min(StripWidth, newWidth) * 4;
        int stripStride = (maxStripFloats & 255) == 0 ? maxStripFloats + 16 : maxStripFloats;
        float[] rowCache = ArrayPool<float>.Shared.Rent(stripStride * 4);
        try
        {
            for (int xStart = 0; xStart < newWidth; xStart += StripWidth)
            {
                int stripLen = Math.Min(StripWidth, newWidth - xStart);
                int stripFloats = stripLen * 4;
                Span<float> slot0 = rowCache.AsSpan(0, stripFloats);
                Span<float> slot1 = rowCache.AsSpan(stripStride, stripFloats);
                Span<float> slot2 = rowCache.AsSpan(stripStride * 2, stripFloats);
                Span<float> slot3 = rowCache.AsSpan(stripStride * 3, stripFloats);
                int c0 = -1, c1 = -1, c2 = -1, c3 = -1;

                for (int y = yStart; y < yEnd; y++)
                {
                    int baseOff = y * 4;
                    int sy0 = yIdx[baseOff];
                    int sy1 = yIdx[baseOff + 1];
                    int sy2 = yIdx[baseOff + 2];
                    int sy3 = yIdx[baseOff + 3];

                    Span<float> r0 = GetOrComputeBicubicRow(srcPixels, srcWidth, sy0, xStart, stripLen, xIdx, xWt, slot0, slot1, slot2, slot3, ref c0, ref c1, ref c2, ref c3);
                    Span<float> r1 = GetOrComputeBicubicRow(srcPixels, srcWidth, sy1, xStart, stripLen, xIdx, xWt, slot0, slot1, slot2, slot3, ref c0, ref c1, ref c2, ref c3);
                    Span<float> r2 = GetOrComputeBicubicRow(srcPixels, srcWidth, sy2, xStart, stripLen, xIdx, xWt, slot0, slot1, slot2, slot3, ref c0, ref c1, ref c2, ref c3);
                    Span<float> r3 = GetOrComputeBicubicRow(srcPixels, srcWidth, sy3, xStart, stripLen, xIdx, xWt, slot0, slot1, slot2, slot3, ref c0, ref c1, ref c2, ref c3);

                    Span<PixelData> dstSpan = dstPixels.AsSpan(y * newWidth + xStart, stripLen);
                    BlendVertical4Rows(r0, yWt[baseOff], r1, yWt[baseOff + 1], r2, yWt[baseOff + 2], r3, yWt[baseOff + 3], dstSpan, stripLen);
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rowCache);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Span<float> GetOrComputeBicubicRow(
        PixelData[] srcPixels,
        int srcWidth,
        int srcY,
        int xStart,
        int stripLen,
        int[] xIdx,
        float[] xWt,
        Span<float> slot0,
        Span<float> slot1,
        Span<float> slot2,
        Span<float> slot3,
        ref int c0,
        ref int c1,
        ref int c2,
        ref int c3)
    {
        switch (srcY & 3)
        {
            case 0:
                if (c0 != srcY)
                {
                    HorizontalBicubicStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot0, xStart, stripLen, xIdx, xWt);
                    c0 = srcY;
                }
                return slot0;
            case 1:
                if (c1 != srcY)
                {
                    HorizontalBicubicStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot1, xStart, stripLen, xIdx, xWt);
                    c1 = srcY;
                }
                return slot1;
            case 2:
                if (c2 != srcY)
                {
                    HorizontalBicubicStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot2, xStart, stripLen, xIdx, xWt);
                    c2 = srcY;
                }
                return slot2;
            default:
                if (c3 != srcY)
                {
                    HorizontalBicubicStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot3, xStart, stripLen, xIdx, xWt);
                    c3 = srcY;
                }
                return slot3;
        }
    }

    private static ImageBuffer ResizeAreaCore(ImageBuffer source, int newWidth, int newHeight)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(newWidth, newHeight);
        int srcWidth = source.Width;
        int srcHeight = source.Height;

        int maxXTaps = newWidth < srcWidth ? srcWidth + newWidth : newWidth * 2;
        int maxYTaps = newHeight < srcHeight ? srcHeight + newHeight : newHeight * 2;
        bool isHorizontalDownscale = newWidth < srcWidth;

        int[]? xStarts = null;
        int[]? xCounts = null;
        int[]? xIdx = null;
        float[]? xWt = null;

        int[]? yStarts = null;
        int[]? yCounts = null;
        int[]? yIdx = null;
        float[]? yWt = null;

        try
        {
            xStarts = ArrayPool<int>.Shared.Rent(newWidth);
            xCounts = ArrayPool<int>.Shared.Rent(newWidth);
            xIdx = ArrayPool<int>.Shared.Rent(maxXTaps);
            xWt = ArrayPool<float>.Shared.Rent(maxXTaps);

            yStarts = ArrayPool<int>.Shared.Rent(newHeight);
            yCounts = ArrayPool<int>.Shared.Rent(newHeight);
            yIdx = ArrayPool<int>.Shared.Rent(maxYTaps);
            yWt = ArrayPool<float>.Shared.Rent(maxYTaps);

            BuildAreaOrBilinearAxis(srcWidth, newWidth, xStarts, xCounts, xIdx, xWt);
            BuildAreaOrBilinearAxis(srcHeight, newHeight, yStarts, yCounts, yIdx, yWt);

            PixelData[] srcPixels = source.Pixels;
            PixelData[] dstPixels = destination.Pixels;

            int bandCount = ComputeBandCount(newWidth, newHeight);
            if (bandCount == 1)
            {
                ProcessAreaBand(srcPixels, srcWidth, dstPixels, newWidth, 0, newHeight, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt, yStarts, yCounts, yIdx, yWt);
            }
            else
            {
                int rowsPerBand = newHeight / bandCount;
                int remainder = newHeight % bandCount;
                Parallel.For(0, bandCount, b =>
                {
                    int yStart = b * rowsPerBand + Math.Min(b, remainder);
                    int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
                    ProcessAreaBand(srcPixels, srcWidth, dstPixels, newWidth, yStart, yEnd, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt, yStarts, yCounts, yIdx, yWt);
                });
            }
        }
        finally
        {
            if (xStarts is not null) ArrayPool<int>.Shared.Return(xStarts);
            if (xCounts is not null) ArrayPool<int>.Shared.Return(xCounts);
            if (xIdx is not null) ArrayPool<int>.Shared.Return(xIdx);
            if (xWt is not null) ArrayPool<float>.Shared.Return(xWt);
            if (yStarts is not null) ArrayPool<int>.Shared.Return(yStarts);
            if (yCounts is not null) ArrayPool<int>.Shared.Return(yCounts);
            if (yIdx is not null) ArrayPool<int>.Shared.Return(yIdx);
            if (yWt is not null) ArrayPool<float>.Shared.Return(yWt);
        }

        return destination;
    }

    private static void ProcessAreaBand(
        PixelData[] srcPixels,
        int srcWidth,
        PixelData[] dstPixels,
        int newWidth,
        int yStart,
        int yEnd,
        bool isHorizontalDownscale,
        int[] xStarts,
        int[] xCounts,
        int[] xIdx,
        float[] xWt,
        int[] yStarts,
        int[] yCounts,
        int[] yIdx,
        float[] yWt)
    {
        int maxStripFloats = Math.Min(StripWidth, newWidth) * 4;
        int stripStride = (maxStripFloats & 255) == 0 ? maxStripFloats + 16 : maxStripFloats;
        float[] work = ArrayPool<float>.Shared.Rent(stripStride * 3);
        try
        {
            for (int xStart = 0; xStart < newWidth; xStart += StripWidth)
            {
                int stripLen = Math.Min(StripWidth, newWidth - xStart);
                int stripFloats = stripLen * 4;
                Span<float> slot0 = work.AsSpan(0, stripFloats);
                Span<float> slot1 = work.AsSpan(stripStride, stripFloats);
                Span<float> vertAcc = work.AsSpan(stripStride * 2, stripFloats);
                int cachedY0 = -1;
                int cachedY1 = -1;

                for (int y = yStart; y < yEnd; y++)
                {
                    int startTap = yStarts[y];
                    int tapCount = yCounts[y];

                    int sy0 = yIdx[startTap];
                    float wy0 = yWt[startTap];
                    Span<float> row0 = GetOrComputeAreaRow(srcPixels, srcWidth, sy0, xStart, stripLen, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt, slot0, slot1, ref cachedY0, ref cachedY1);
                    ScaleStrip(row0, wy0, vertAcc);

                    for (int k = 1; k < tapCount; k++)
                    {
                        int sy = yIdx[startTap + k];
                        float wy = yWt[startTap + k];
                        Span<float> rowK = GetOrComputeAreaRow(srcPixels, srcWidth, sy, xStart, stripLen, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt, slot0, slot1, ref cachedY0, ref cachedY1);
                        AccumulateStrip(rowK, wy, vertAcc);
                    }

                    Span<PixelData> dstSpan = dstPixels.AsSpan(y * newWidth + xStart, stripLen);
                    StoreFloatStripToPixels(vertAcc, dstSpan, stripLen);
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(work);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Span<float> GetOrComputeAreaRow(
        PixelData[] srcPixels,
        int srcWidth,
        int srcY,
        int xStart,
        int stripLen,
        bool isHorizontalDownscale,
        int[] xStarts,
        int[] xCounts,
        int[] xIdx,
        float[] xWt,
        Span<float> slot0,
        Span<float> slot1,
        ref int cachedY0,
        ref int cachedY1)
    {
        if ((srcY & 1) == 0)
        {
            if (cachedY0 != srcY)
            {
                HorizontalAreaStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot0, xStart, stripLen, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt);
                cachedY0 = srcY;
            }
            return slot0;
        }
        else
        {
            if (cachedY1 != srcY)
            {
                HorizontalAreaStrip(srcPixels.AsSpan(srcY * srcWidth, srcWidth), slot1, xStart, stripLen, isHorizontalDownscale, xStarts, xCounts, xIdx, xWt);
                cachedY1 = srcY;
            }
            return slot1;
        }
    }

    private static int ComputeBandCount(int newWidth, int newHeight)
    {
        if (newWidth * newHeight < PixelOperations.ParallelPixelThreshold ||
            Environment.ProcessorCount <= 1 ||
            newHeight < 4)
        {
            return 1;
        }

        return Math.Clamp(newHeight / 4, 1, Environment.ProcessorCount);
    }

    private static void BuildBilinearAxis(int srcLen, int dstLen, int[] indices, float[] weights)
    {
        double scale = (double)srcLen / dstLen;
        int maxIdx = srcLen - 1;

        for (int d = 0; d < dstLen; d++)
        {
            double center = (d + 0.5) * scale - 0.5;
            int i0 = (int)Math.Floor(center);
            float frac = (float)(center - i0);

            int baseOff = d * 2;
            indices[baseOff] = Math.Clamp(i0, 0, maxIdx);
            indices[baseOff + 1] = Math.Clamp(i0 + 1, 0, maxIdx);
            weights[baseOff] = 1.0f - frac;
            weights[baseOff + 1] = frac;
        }
    }

    private static void BuildBicubicAxis(int srcLen, int dstLen, int[] indices, float[] weights)
    {
        double scale = (double)srcLen / dstLen;
        int maxIdx = srcLen - 1;

        for (int d = 0; d < dstLen; d++)
        {
            double center = (d + 0.5) * scale - 0.5;
            int iBase = (int)Math.Floor(center);
            double t = center - iBase;

            double w0 = CatmullRomWeight(t + 1.0);
            double w1 = CatmullRomWeight(t);
            double w2 = CatmullRomWeight(1.0 - t);
            double w3 = CatmullRomWeight(2.0 - t);
            double invSum = 1.0 / (w0 + w1 + w2 + w3);

            int baseOff = d * 4;
            indices[baseOff] = Math.Clamp(iBase - 1, 0, maxIdx);
            indices[baseOff + 1] = Math.Clamp(iBase, 0, maxIdx);
            indices[baseOff + 2] = Math.Clamp(iBase + 1, 0, maxIdx);
            indices[baseOff + 3] = Math.Clamp(iBase + 2, 0, maxIdx);

            weights[baseOff] = (float)(w0 * invSum);
            weights[baseOff + 1] = (float)(w1 * invSum);
            weights[baseOff + 2] = (float)(w2 * invSum);
            weights[baseOff + 3] = (float)(w3 * invSum);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double CatmullRomWeight(double x)
    {
        if (x < 1.0)
            return ((1.5 * x - 2.5) * x) * x + 1.0;
        if (x < 2.0)
            return ((-0.5 * x + 2.5) * x - 4.0) * x + 2.0;
        return 0.0;
    }

    private static void BuildAreaOrBilinearAxis(int srcLen, int dstLen, int[] starts, int[] counts, int[] indices, float[] weights)
    {
        if (dstLen >= srcLen)
        {
            double scale = (double)srcLen / dstLen;
            int maxIdx = srcLen - 1;
            int cursor = 0;

            for (int d = 0; d < dstLen; d++)
            {
                double center = (d + 0.5) * scale - 0.5;
                int i0 = (int)Math.Floor(center);
                float frac = (float)(center - i0);

                starts[d] = cursor;
                counts[d] = 2;
                indices[cursor] = Math.Clamp(i0, 0, maxIdx);
                weights[cursor] = 1.0f - frac;
                indices[cursor + 1] = Math.Clamp(i0 + 1, 0, maxIdx);
                weights[cursor + 1] = frac;
                cursor += 2;
            }
            return;
        }

        double boxScale = (double)srcLen / dstLen;
        int tapCursor = 0;

        for (int d = 0; d < dstLen; d++)
        {
            double srcStart = d * boxScale;
            double srcEnd = (d + 1) * boxScale;
            int first = Math.Max(0, (int)Math.Floor(srcStart));
            int last = Math.Min(srcLen - 1, (int)Math.Ceiling(srcEnd) - 1);
            if (last < first)
                last = first;

            starts[d] = tapCursor;
            int count = 0;
            double sum = 0.0;

            for (int s = first; s <= last; s++)
            {
                double overlap = Math.Min(srcEnd, s + 1.0) - Math.Max(srcStart, (double)s);
                if (overlap > 0.0)
                {
                    indices[tapCursor] = s;
                    weights[tapCursor] = (float)overlap;
                    sum += overlap;
                    tapCursor++;
                    count++;
                }
            }

            if (count == 0)
            {
                indices[tapCursor] = Math.Clamp((int)Math.Floor(srcStart), 0, srcLen - 1);
                weights[tapCursor] = 1.0f;
                tapCursor++;
                counts[d] = 1;
            }
            else
            {
                float invSum = (float)(1.0 / sum);
                int start = starts[d];
                for (int k = 0; k < count; k++)
                    weights[start + k] *= invSum;
                counts[d] = count;
            }
        }
    }

    private static void HorizontalBilinearStrip(
        ReadOnlySpan<PixelData> srcRow,
        Span<float> dstFloats,
        int xStart,
        int stripLen,
        int[] xIdx,
        float[] xWt)
    {
        ref byte srcRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(srcRow));
        ref float dstRef = ref MemoryMarshal.GetReference(dstFloats);
        ref int idxRef = ref MemoryMarshal.GetArrayDataReference(xIdx);
        ref float wtRef = ref MemoryMarshal.GetArrayDataReference(xWt);

        if (Fma.IsSupported)
        {
            for (int i = 0; i < stripLen; i++)
            {
                int off = (xStart + i) * 2;
                Vector128<float> p0 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off));
                Vector128<float> p1 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 1));
                Vector128<float> px = Fma.MultiplyAdd(p1 - p0, Vector128.Create(Unsafe.Add(ref wtRef, off + 1)), p0);
                px.StoreUnsafe(ref dstRef, (nuint)(i * 4));
            }
            return;
        }

        for (int i = 0; i < stripLen; i++)
        {
            int off = (xStart + i) * 2;
            Vector128<float> p0 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off));
            Vector128<float> p1 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 1));
            Vector128<float> px = p0 + (p1 - p0) * Unsafe.Add(ref wtRef, off + 1);
            px.StoreUnsafe(ref dstRef, (nuint)(i * 4));
        }
    }

    private static void HorizontalBicubicStrip(
        ReadOnlySpan<PixelData> srcRow,
        Span<float> dstFloats,
        int xStart,
        int stripLen,
        int[] xIdx,
        float[] xWt)
    {
        ref byte srcRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(srcRow));
        ref float dstRef = ref MemoryMarshal.GetReference(dstFloats);
        ref int idxRef = ref MemoryMarshal.GetArrayDataReference(xIdx);
        ref float wtRef = ref MemoryMarshal.GetArrayDataReference(xWt);

        if (Fma.IsSupported)
        {
            for (int i = 0; i < stripLen; i++)
            {
                int off = (xStart + i) * 4;
                Vector128<float> p0 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off));
                Vector128<float> p1 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 1));
                Vector128<float> p2 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 2));
                Vector128<float> p3 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 3));

                Vector128<float> px = p0 * Unsafe.Add(ref wtRef, off);
                px = Fma.MultiplyAdd(p1, Vector128.Create(Unsafe.Add(ref wtRef, off + 1)), px);
                px = Fma.MultiplyAdd(p2, Vector128.Create(Unsafe.Add(ref wtRef, off + 2)), px);
                px = Fma.MultiplyAdd(p3, Vector128.Create(Unsafe.Add(ref wtRef, off + 3)), px);
                px.StoreUnsafe(ref dstRef, (nuint)(i * 4));
            }
            return;
        }

        for (int i = 0; i < stripLen; i++)
        {
            int off = (xStart + i) * 4;
            Vector128<float> p0 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off));
            Vector128<float> p1 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 1));
            Vector128<float> p2 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 2));
            Vector128<float> p3 = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, off + 3));

            Vector128<float> px = p0 * Unsafe.Add(ref wtRef, off)
                                + p1 * Unsafe.Add(ref wtRef, off + 1)
                                + p2 * Unsafe.Add(ref wtRef, off + 2)
                                + p3 * Unsafe.Add(ref wtRef, off + 3);
            px.StoreUnsafe(ref dstRef, (nuint)(i * 4));
        }
    }

    private static void HorizontalAreaStrip(
        ReadOnlySpan<PixelData> srcRow,
        Span<float> dstFloats,
        int xStart,
        int stripLen,
        bool isHorizontalDownscale,
        int[] xStarts,
        int[] xCounts,
        int[] xIdx,
        float[] xWt)
    {
        ref byte srcRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(srcRow));
        ref float dstRef = ref MemoryMarshal.GetReference(dstFloats);
        ref int startsRef = ref MemoryMarshal.GetArrayDataReference(xStarts);
        ref int countsRef = ref MemoryMarshal.GetArrayDataReference(xCounts);
        ref int idxRef = ref MemoryMarshal.GetArrayDataReference(xIdx);
        ref float wtRef = ref MemoryMarshal.GetArrayDataReference(xWt);

        if (isHorizontalDownscale && Avx512F.IsSupported && BitConverter.IsLittleEndian)
        {
            var shufW = Vector512.Create(0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3);
            for (int i = 0; i < stripLen; i++)
            {
                int dx = xStart + i;
                int tapStart = Unsafe.Add(ref startsRef, dx);
                int tapCount = Unsafe.Add(ref countsRef, dx);
                int srcIdx = Unsafe.Add(ref idxRef, tapStart);

                int k = 0;
                Vector128<float> sum128 = Vector128<float>.Zero;

                if (tapCount >= 4)
                {
                    Vector512<float> acc4 = Vector512<float>.Zero;
                    int simdEnd = tapCount - 4;
                    for (; k <= simdEnd; k += 4)
                    {
                        Vector128<byte> raw4 = Vector128.LoadUnsafe(ref srcRef, (nuint)((srcIdx + k) * 4));
                        Vector512<float> px4 = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(raw4));
                        Vector128<float> w4 = Vector128.LoadUnsafe(ref wtRef, (nuint)(tapStart + k));
                        Vector512<float> wExpanded = Vector512.Shuffle(w4.ToVector256Unsafe().ToVector512Unsafe(), shufW);
                        acc4 = Avx512F.FusedMultiplyAdd(px4, wExpanded, acc4);
                    }

                    Vector256<float> sum256 = acc4.GetLower() + acc4.GetUpper();
                    sum128 = sum256.GetLower() + sum256.GetUpper();
                }

                for (; k < tapCount; k++)
                {
                    Vector128<float> p = LoadPixelAsVector128(ref srcRef, srcIdx + k);
                    sum128 = Fma.IsSupported
                        ? Fma.MultiplyAdd(p, Vector128.Create(Unsafe.Add(ref wtRef, tapStart + k)), sum128)
                        : sum128 + p * Unsafe.Add(ref wtRef, tapStart + k);
                }

                sum128.StoreUnsafe(ref dstRef, (nuint)(i * 4));
            }
            return;
        }

        if (isHorizontalDownscale && Avx2.IsSupported && BitConverter.IsLittleEndian)
        {
            bool hasFma = Fma.IsSupported;
            for (int i = 0; i < stripLen; i++)
            {
                int dx = xStart + i;
                int tapStart = Unsafe.Add(ref startsRef, dx);
                int tapCount = Unsafe.Add(ref countsRef, dx);
                int srcIdx = Unsafe.Add(ref idxRef, tapStart);

                int k = 0;
                Vector128<float> sum128 = Vector128<float>.Zero;

                if (tapCount >= 2)
                {
                    Vector256<float> acc2 = Vector256<float>.Zero;
                    int simdEnd = tapCount - 2;
                    for (; k <= simdEnd; k += 2)
                    {
                        ulong raw2 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcRef, (srcIdx + k) * 4));
                        Vector256<float> px2 = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(raw2).AsByte()));
                        var w0 = Vector128.Create(Unsafe.Add(ref wtRef, tapStart + k));
                        var w1 = Vector128.Create(Unsafe.Add(ref wtRef, tapStart + k + 1));
                        Vector256<float> w2 = Vector256.Create(w0, w1);
                        acc2 = hasFma ? Fma.MultiplyAdd(px2, w2, acc2) : acc2 + px2 * w2;
                    }

                    sum128 = acc2.GetLower() + acc2.GetUpper();
                }

                for (; k < tapCount; k++)
                {
                    Vector128<float> p = LoadPixelAsVector128(ref srcRef, srcIdx + k);
                    sum128 += p * Unsafe.Add(ref wtRef, tapStart + k);
                }

                sum128.StoreUnsafe(ref dstRef, (nuint)(i * 4));
            }
            return;
        }

        for (int i = 0; i < stripLen; i++)
        {
            int dx = xStart + i;
            int tapStart = Unsafe.Add(ref startsRef, dx);
            int tapCount = Unsafe.Add(ref countsRef, dx);

            Vector128<float> acc = LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, tapStart)) * Unsafe.Add(ref wtRef, tapStart);
            for (int k = 1; k < tapCount; k++)
            {
                int tapOff = tapStart + k;
                acc += LoadPixelAsVector128(ref srcRef, Unsafe.Add(ref idxRef, tapOff)) * Unsafe.Add(ref wtRef, tapOff);
            }

            acc.StoreUnsafe(ref dstRef, (nuint)(i * 4));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> LoadPixelAsVector128(ref byte srcBytes, int pixelIndex)
    {
        if (Sse41.IsSupported && BitConverter.IsLittleEndian)
        {
            uint packed = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref srcBytes, pixelIndex * 4));
            return Vector128.ConvertToSingle(Sse41.ConvertToVector128Int32(Vector128.CreateScalarUnsafe(packed).AsByte()));
        }

        int bOff = pixelIndex * 4;
        return Vector128.Create(
            (float)Unsafe.Add(ref srcBytes, bOff),
            (float)Unsafe.Add(ref srcBytes, bOff + 1),
            (float)Unsafe.Add(ref srcBytes, bOff + 2),
            (float)Unsafe.Add(ref srcBytes, bOff + 3));
    }

    private static void BlendVertical2Rows(
        ReadOnlySpan<float> row0,
        float w0,
        ReadOnlySpan<float> row1,
        float w1,
        Span<PixelData> dstPixels,
        int pixelCount)
    {
        ref float r0 = ref MemoryMarshal.GetReference(row0);
        ref float r1 = ref MemoryMarshal.GetReference(row1);
        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(dstPixels));

        int i = 0;

        if (Avx512F.IsSupported && BitConverter.IsLittleEndian && pixelCount >= 4)
        {
            var vw0 = Vector512.Create(w0);
            var vw1 = Vector512.Create(w1);
            var zero = Vector512<float>.Zero;
            var max255 = Vector512.Create(255.0f);
            var half = Vector512.Create(0.5f);
            int simdEnd = pixelCount - 4;

            for (; i <= simdEnd; i += 4)
            {
                int fOff = i * 4;
                Vector512<float> acc = Avx512F.FusedMultiplyAdd(
                    Vector512.LoadUnsafe(ref r1, (nuint)fOff),
                    vw1,
                    Vector512.LoadUnsafe(ref r0, (nuint)fOff) * vw0);
                StoreVector512ToPixels(acc, zero, max255, half, ref dstRef, fOff);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && pixelCount - i >= 2)
        {
            var vw0 = Vector256.Create(w0);
            var vw1 = Vector256.Create(w1);
            var zero = Vector256<float>.Zero;
            var max255 = Vector256.Create(255.0f);
            var half = Vector256.Create(0.5f);
            bool hasFma = Fma.IsSupported;
            int simdEnd = pixelCount - 2;

            for (; i <= simdEnd; i += 2)
            {
                int fOff = i * 4;
                Vector256<float> acc = Vector256.LoadUnsafe(ref r0, (nuint)fOff) * vw0;
                Vector256<float> v1 = Vector256.LoadUnsafe(ref r1, (nuint)fOff);
                acc = hasFma ? Fma.MultiplyAdd(v1, vw1, acc) : acc + v1 * vw1;
                StoreVector256ToPixels(acc, zero, max255, half, ref dstRef, fOff);
            }
        }

        for (; i < pixelCount; i++)
        {
            int fOff = i * 4;
            for (int c = 0; c < 4; c++)
            {
                float v = Unsafe.Add(ref r0, fOff + c) * w0 + Unsafe.Add(ref r1, fOff + c) * w1;
                Unsafe.Add(ref dstRef, fOff + c) = (byte)(Math.Clamp(v, 0.0f, 255.0f) + 0.5f);
            }
        }
    }

    private static void BlendVertical4Rows(
        ReadOnlySpan<float> row0,
        float w0,
        ReadOnlySpan<float> row1,
        float w1,
        ReadOnlySpan<float> row2,
        float w2,
        ReadOnlySpan<float> row3,
        float w3,
        Span<PixelData> dstPixels,
        int pixelCount)
    {
        ref float r0 = ref MemoryMarshal.GetReference(row0);
        ref float r1 = ref MemoryMarshal.GetReference(row1);
        ref float r2 = ref MemoryMarshal.GetReference(row2);
        ref float r3 = ref MemoryMarshal.GetReference(row3);
        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(dstPixels));

        int i = 0;

        if (Avx512F.IsSupported && BitConverter.IsLittleEndian && pixelCount >= 4)
        {
            var vw0 = Vector512.Create(w0);
            var vw1 = Vector512.Create(w1);
            var vw2 = Vector512.Create(w2);
            var vw3 = Vector512.Create(w3);
            var zero = Vector512<float>.Zero;
            var max255 = Vector512.Create(255.0f);
            var half = Vector512.Create(0.5f);
            int simdEnd = pixelCount - 4;

            for (; i <= simdEnd; i += 4)
            {
                int fOff = i * 4;
                Vector512<float> acc = Vector512.LoadUnsafe(ref r0, (nuint)fOff) * vw0;
                acc = Avx512F.FusedMultiplyAdd(Vector512.LoadUnsafe(ref r1, (nuint)fOff), vw1, acc);
                acc = Avx512F.FusedMultiplyAdd(Vector512.LoadUnsafe(ref r2, (nuint)fOff), vw2, acc);
                acc = Avx512F.FusedMultiplyAdd(Vector512.LoadUnsafe(ref r3, (nuint)fOff), vw3, acc);
                StoreVector512ToPixels(acc, zero, max255, half, ref dstRef, fOff);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && pixelCount - i >= 2)
        {
            var vw0 = Vector256.Create(w0);
            var vw1 = Vector256.Create(w1);
            var vw2 = Vector256.Create(w2);
            var vw3 = Vector256.Create(w3);
            var zero = Vector256<float>.Zero;
            var max255 = Vector256.Create(255.0f);
            var half = Vector256.Create(0.5f);
            int simdEnd = pixelCount - 2;

            for (; i <= simdEnd; i += 2)
            {
                int fOff = i * 4;
                Vector256<float> acc = Vector256.LoadUnsafe(ref r0, (nuint)fOff) * vw0
                                     + Vector256.LoadUnsafe(ref r1, (nuint)fOff) * vw1
                                     + Vector256.LoadUnsafe(ref r2, (nuint)fOff) * vw2
                                     + Vector256.LoadUnsafe(ref r3, (nuint)fOff) * vw3;
                StoreVector256ToPixels(acc, zero, max255, half, ref dstRef, fOff);
            }
        }

        for (; i < pixelCount; i++)
        {
            int fOff = i * 4;
            for (int c = 0; c < 4; c++)
            {
                float v = Unsafe.Add(ref r0, fOff + c) * w0
                        + Unsafe.Add(ref r1, fOff + c) * w1
                        + Unsafe.Add(ref r2, fOff + c) * w2
                        + Unsafe.Add(ref r3, fOff + c) * w3;
                Unsafe.Add(ref dstRef, fOff + c) = (byte)(Math.Clamp(v, 0.0f, 255.0f) + 0.5f);
            }
        }
    }

    private static void ScaleStrip(ReadOnlySpan<float> src, float weight, Span<float> dst)
    {
        ref float sRef = ref MemoryMarshal.GetReference(src);
        ref float dRef = ref MemoryMarshal.GetReference(dst);
        int len = dst.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= 16)
        {
            var vw = Vector512.Create(weight);
            int simdEnd = len - 16;
            for (; i <= simdEnd; i += 16)
                (Vector512.LoadUnsafe(ref sRef, (nuint)i) * vw).StoreUnsafe(ref dRef, (nuint)i);
        }

        if (Vector256.IsHardwareAccelerated && len - i >= 8)
        {
            var vw = Vector256.Create(weight);
            int simdEnd = len - 8;
            for (; i <= simdEnd; i += 8)
                (Vector256.LoadUnsafe(ref sRef, (nuint)i) * vw).StoreUnsafe(ref dRef, (nuint)i);
        }

        for (; i < len; i++)
            Unsafe.Add(ref dRef, i) = Unsafe.Add(ref sRef, i) * weight;
    }

    private static void AccumulateStrip(ReadOnlySpan<float> src, float weight, Span<float> dst)
    {
        ref float sRef = ref MemoryMarshal.GetReference(src);
        ref float dRef = ref MemoryMarshal.GetReference(dst);
        int len = dst.Length;
        int i = 0;

        if (Avx512F.IsSupported && len >= 16)
        {
            var vw = Vector512.Create(weight);
            int simdEnd = len - 16;
            for (; i <= simdEnd; i += 16)
            {
                Vector512<float> acc = Avx512F.FusedMultiplyAdd(
                    Vector512.LoadUnsafe(ref sRef, (nuint)i),
                    vw,
                    Vector512.LoadUnsafe(ref dRef, (nuint)i));
                acc.StoreUnsafe(ref dRef, (nuint)i);
            }
        }

        if (Avx2.IsSupported && len - i >= 8)
        {
            var vw = Vector256.Create(weight);
            bool hasFma = Fma.IsSupported;
            int simdEnd = len - 8;
            for (; i <= simdEnd; i += 8)
            {
                Vector256<float> sVec = Vector256.LoadUnsafe(ref sRef, (nuint)i);
                Vector256<float> dVec = Vector256.LoadUnsafe(ref dRef, (nuint)i);
                Vector256<float> acc = hasFma ? Fma.MultiplyAdd(sVec, vw, dVec) : dVec + sVec * vw;
                acc.StoreUnsafe(ref dRef, (nuint)i);
            }
        }

        for (; i < len; i++)
            Unsafe.Add(ref dRef, i) += Unsafe.Add(ref sRef, i) * weight;
    }

    private static void StoreFloatStripToPixels(ReadOnlySpan<float> src, Span<PixelData> dstPixels, int pixelCount)
    {
        ref float sRef = ref MemoryMarshal.GetReference(src);
        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(dstPixels));
        int i = 0;

        if (Avx512F.IsSupported && BitConverter.IsLittleEndian && pixelCount >= 4)
        {
            var zero = Vector512<float>.Zero;
            var max255 = Vector512.Create(255.0f);
            var half = Vector512.Create(0.5f);
            int simdEnd = pixelCount - 4;
            for (; i <= simdEnd; i += 4)
            {
                int fOff = i * 4;
                StoreVector512ToPixels(Vector512.LoadUnsafe(ref sRef, (nuint)fOff), zero, max255, half, ref dstRef, fOff);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && pixelCount - i >= 2)
        {
            var zero = Vector256<float>.Zero;
            var max255 = Vector256.Create(255.0f);
            var half = Vector256.Create(0.5f);
            int simdEnd = pixelCount - 2;
            for (; i <= simdEnd; i += 2)
            {
                int fOff = i * 4;
                StoreVector256ToPixels(Vector256.LoadUnsafe(ref sRef, (nuint)fOff), zero, max255, half, ref dstRef, fOff);
            }
        }

        for (; i < pixelCount; i++)
        {
            int fOff = i * 4;
            for (int c = 0; c < 4; c++)
            {
                float v = Unsafe.Add(ref sRef, fOff + c);
                Unsafe.Add(ref dstRef, fOff + c) = (byte)(Math.Clamp(v, 0.0f, 255.0f) + 0.5f);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreVector512ToPixels(
        Vector512<float> acc,
        Vector512<float> zero,
        Vector512<float> max255,
        Vector512<float> half,
        ref byte dstRef,
        int fOff)
    {
        Vector512<float> clamped = Vector512.Min(Vector512.Max(acc, zero), max255) + half;
        Vector512<uint> ints = Avx512F.ConvertToVector512Int32WithTruncation(clamped).AsUInt32();
        Vector256<ushort> u16 = Vector512.Narrow(ints, ints).GetLower();
        Vector128<byte> packed = Vector256.Narrow(u16, u16).GetLower();
        packed.StoreUnsafe(ref dstRef, (nuint)fOff);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreVector256ToPixels(
        Vector256<float> acc,
        Vector256<float> zero,
        Vector256<float> max255,
        Vector256<float> half,
        ref byte dstRef,
        int fOff)
    {
        Vector256<float> clamped = Vector256.Min(Vector256.Max(acc, zero), max255) + half;
        Vector256<uint> ints = Avx.ConvertToVector256Int32WithTruncation(clamped).AsUInt32();
        Vector128<ushort> u16 = Vector256.Narrow(ints, ints).GetLower();
        Vector128<byte> bytes = Vector128.Narrow(u16, u16);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref dstRef, fOff), bytes.AsUInt64().GetElement(0));
    }
}
