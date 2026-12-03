using System.Buffers;
using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Provides a base class for in-place 2D spatial convolution filters using pooled ring buffers and parallel banded seam snapshots.
/// </summary>
public abstract class ConvolutionFilterBase : IFilter
{
    private BorderMode _borderMode;

    /// <summary>
    /// Initializes a new <see cref="ConvolutionFilterBase"/> with <see cref="BorderMode.Clamp"/> border handling.
    /// </summary>
    protected ConvolutionFilterBase() : this(BorderMode.Clamp)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="ConvolutionFilterBase"/> with the specified default border handling mode.
    /// </summary>
    /// <param name="defaultBorderMode">The border handling mode for out-of-bounds pixels.</param>
    protected ConvolutionFilterBase(BorderMode defaultBorderMode)
    {
        _borderMode = ConvolutionSimdHelper.ValidateBorderMode(defaultBorderMode);
    }

    /// <summary>
    /// Gets or sets how out-of-bounds pixels at image borders are handled.
    /// </summary>
    public BorderMode BorderMode
    {
        get => _borderMode;
        set => _borderMode = ConvolutionSimdHelper.ValidateBorderMode(value);
    }

    /// <summary>
    /// Gets the odd-sized square 2D convolution kernel.
    /// </summary>
    protected abstract double[,] Kernel { get; }

    /// <summary>
    /// Gets the scaling multiplier applied to the accumulated kernel sum. Defaults to <c>1.0</c>.
    /// </summary>
    protected virtual double Factor { get; } = 1.0;

    /// <summary>
    /// Gets the constant offset added after scaling the accumulated kernel sum. Defaults to <c>0.0</c>.
    /// </summary>
    protected virtual double Bias { get; } = 0.0;

    /// <summary>
    /// Gets a value indicating whether to take the absolute value of the accumulated kernel sum before scaling. Defaults to <c>false</c>.
    /// </summary>
    protected virtual bool UseAbsoluteValue { get; } = false;

    /// <inheritdoc />
    public virtual void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        int width = buffer.Width;
        int height = buffer.Height;
        PixelData[] pixels = buffer.Pixels;

        double[,] kernel2D = Kernel;
        int kernelSize = kernel2D.GetLength(0);
        int kernelOffset = kernelSize / 2;
        BorderMode borderMode = _borderMode;

        if (kernelSize <= 0 || kernel2D.GetLength(1) != kernelSize || width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return;

        int kernelElements = kernelSize * kernelSize;
        double[] flatKernel = ArrayPool<double>.Shared.Rent(kernelElements);

        try
        {
            for (int ky = 0; ky < kernelSize; ky++)
            {
                for (int kx = 0; kx < kernelSize; kx++)
                    flatKernel[ky * kernelSize + kx] = kernel2D[ky, kx];
            }

            double factor = Factor;
            double bias = Bias;
            bool useAbs = UseAbsoluteValue;

            var (bandCount, seams, bottomTail, tailStartRow) = ConvolutionSimdHelper.PrepareBands(
                pixels,
                width,
                height,
                kernelOffset,
                borderMode,
                out int interiorStart,
                out int interiorRows,
                out int rowsPerBand,
                out int remainderRows);

            if (bandCount == 0)
                return;

            try
            {
                if (bandCount == 1)
                {
                    ProcessGenericBand(pixels, null, bottomTail, tailStartRow, width, height, kernelSize, kernelOffset, flatKernel, factor, bias, useAbs, borderMode, 0, 1, interiorStart, interiorStart + interiorRows);
                }
                else
                {
                    Parallel.For(0, bandCount, bandIndex =>
                    {
                        ConvolutionSimdHelper.GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                        ProcessGenericBand(pixels, seams, bottomTail, tailStartRow, width, height, kernelSize, kernelOffset, flatKernel, factor, bias, useAbs, borderMode, bandIndex, bandCount, y0, y1);
                    });
                }
            }
            finally
            {
                ConvolutionSimdHelper.ReturnBands(seams, bottomTail);
            }
        }
        finally
        {
            ArrayPool<double>.Shared.Return(flatKernel);
        }
    }

    private static void ProcessGenericBand(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int kernelSize,
        int kernelOffset,
        double[] flatKernel,
        double factor,
        double bias,
        bool useAbs,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        bool includeBorders = borderMode != BorderMode.Preserve;
        int paddedWidth = includeBorders ? width + 2 * kernelOffset : width;
        int xStart = includeBorders ? 0 : kernelOffset;
        int xEnd = includeBorders ? width : width - kernelOffset;

        PixelData[] ring = ArrayPool<PixelData>.Shared.Rent(kernelSize * paddedWidth);
        try
        {
            for (int i = 0; i < kernelSize - 1; i++)
            {
                ReadOnlySpan<PixelData> srcRow = ConvolutionSimdHelper.GetSourceRow(
                    pixels, seams, bottomTail, tailStartRow, width, height, kernelOffset, borderMode, bandIndex, bandCount, y0, y1, y0 - kernelOffset + i, out _);
                CopyRowToRing(srcRow, ring.AsSpan(i * paddedWidth, paddedWidth), width, kernelOffset, borderMode);
            }

            int nextSlot = kernelSize - 1;
            int topSlot = 0;

            for (int y = y0; y < y1; y++)
            {
                ReadOnlySpan<PixelData> nextSrcRow = ConvolutionSimdHelper.GetSourceRow(
                    pixels, seams, bottomTail, tailStartRow, width, height, kernelOffset, borderMode, bandIndex, bandCount, y0, y1, y + kernelOffset, out _);
                CopyRowToRing(nextSrcRow, ring.AsSpan(nextSlot * paddedWidth, paddedWidth), width, kernelOffset, borderMode);

                Span<PixelData> dstRow = pixels.AsSpan(y * width, width);

                for (int x = xStart; x < xEnd; x++)
                {
                    double sumR = 0, sumG = 0, sumB = 0;
                    int ringX = includeBorders ? x : x - kernelOffset;

                    for (int ky = 0; ky < kernelSize; ky++)
                    {
                        int slot = topSlot + ky;
                        if (slot >= kernelSize)
                            slot -= kernelSize;

                        int ringOffset = slot * paddedWidth + ringX;
                        int kOffset = ky * kernelSize;

                        for (int kx = 0; kx < kernelSize; kx++)
                        {
                            PixelData p = ring[ringOffset + kx];
                            double k = flatKernel[kOffset + kx];
                            sumR += p.R * k;
                            sumG += p.G * k;
                            sumB += p.B * k;
                        }
                    }

                    if (useAbs)
                    {
                        sumR = Math.Abs(sumR);
                        sumG = Math.Abs(sumG);
                        sumB = Math.Abs(sumB);
                    }

                    byte finalR = (byte)Math.Clamp(factor * sumR + bias, byte.MinValue, byte.MaxValue);
                    byte finalG = (byte)Math.Clamp(factor * sumG + bias, byte.MinValue, byte.MaxValue);
                    byte finalB = (byte)Math.Clamp(factor * sumB + bias, byte.MinValue, byte.MaxValue);
                    dstRow[x] = new PixelData(finalR, finalG, finalB, dstRow[x].A);
                }

                nextSlot++;
                if (nextSlot == kernelSize)
                    nextSlot = 0;

                topSlot++;
                if (topSlot == kernelSize)
                    topSlot = 0;
            }
        }
        finally
        {
            ArrayPool<PixelData>.Shared.Return(ring);
        }
    }

    private static void CopyRowToRing(
        ReadOnlySpan<PixelData> srcRow,
        Span<PixelData> ringRow,
        int width,
        int kernelOffset,
        BorderMode borderMode)
    {
        if (borderMode == BorderMode.Preserve)
        {
            srcRow.CopyTo(ringRow);
            return;
        }

        for (int i = 0; i < kernelOffset; i++)
            ringRow[i] = srcRow[ConvolutionSimdHelper.MapCoordinate(i - kernelOffset, width, borderMode)];

        srcRow.CopyTo(ringRow.Slice(kernelOffset, width));

        for (int i = 0; i < kernelOffset; i++)
            ringRow[kernelOffset + width + i] = srcRow[ConvolutionSimdHelper.MapCoordinate(width + i, width, borderMode)];
    }
}
