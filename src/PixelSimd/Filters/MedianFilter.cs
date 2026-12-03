using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using PixelSimd.Internal;

namespace PixelSimd.Filters;

/// <summary>
/// Applies a SIMD-accelerated 2D median filter in place while preserving alpha.
/// Uses an exact 19-comparator sorting network for 3x3 kernels and Perreault-Hébert O(1) constant-time histogram filtering for 5x5..31x31 kernels.
/// </summary>
public sealed class MedianFilter : IFilter
{
    private const int MinKernelSize = 3;
    private const int MaxKernelSize = 31;
    private const int MaxStripCols = 128;

    private int _kernelSize = MinKernelSize;
    private BorderMode _borderMode = BorderMode.Clamp;

    /// <summary>
    /// Gets or sets the odd median kernel size, clamped to [3, 31]. Even values are rounded up to the next odd integer. Defaults to 3.
    /// </summary>
    public int KernelSize
    {
        get => _kernelSize;
        set => _kernelSize = NormalizeKernelSize(value);
    }

    /// <summary>
    /// Gets or sets how out-of-bounds pixels are handled at image borders. Defaults to <see cref="BorderMode.Clamp"/>.
    /// </summary>
    public BorderMode BorderMode
    {
        get => _borderMode;
        set => _borderMode = ConvolutionSimdHelper.ValidateBorderMode(value);
    }

    /// <summary>
    /// Initializes a new <see cref="MedianFilter"/> with the default 3x3 kernel size and <see cref="BorderMode.Clamp"/> border handling.
    /// </summary>
    public MedianFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="MedianFilter"/> with the default 3x3 kernel size and the specified border handling mode.
    /// </summary>
    /// <param name="borderMode">How out-of-bounds border pixels are handled.</param>
    public MedianFilter(BorderMode borderMode)
    {
        _borderMode = ConvolutionSimdHelper.ValidateBorderMode(borderMode);
    }

    /// <summary>
    /// Initializes a new <see cref="MedianFilter"/> with the specified kernel size and border handling mode.
    /// </summary>
    /// <param name="kernelSize">Odd kernel dimension in the range [3, 31] (even values are rounded up).</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    public MedianFilter(int kernelSize, BorderMode borderMode = BorderMode.Clamp)
    {
        _kernelSize = NormalizeKernelSize(kernelSize);
        _borderMode = ConvolutionSimdHelper.ValidateBorderMode(borderMode);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        int width = buffer.Width;
        int height = buffer.Height;
        PixelData[] pixels = buffer.Pixels;
        int kernelSize = _kernelSize;
        BorderMode borderMode = _borderMode;

        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return;

        if (kernelSize == 3)
        {
            Apply3x3(pixels, width, height, borderMode);
        }
        else
        {
            ApplyCtmf(pixels, width, height, kernelSize, borderMode);
        }
    }

    internal static int NormalizeKernelSize(int value)
    {
        int clamped = Math.Clamp(value, MinKernelSize, MaxKernelSize);
        return (clamped & 1) == 0 ? clamped + 1 : clamped;
    }

    private static void Apply3x3(PixelData[] pixels, int width, int height, BorderMode borderMode)
    {
        var (bandCount, seams, bottomTail, tailStartRow) = ConvolutionSimdHelper.PrepareBands(
            pixels,
            width,
            height,
            radius: 1,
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
                Process3x3Band(pixels, null, bottomTail, tailStartRow, width, height, borderMode, bandIndex: 0, bandCount: 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    ConvolutionSimdHelper.GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    Process3x3Band(pixels, seams, bottomTail, tailStartRow, width, height, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ConvolutionSimdHelper.ReturnBands(seams, bottomTail);
        }
    }

    private static void Process3x3Band(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        PixelData[] ring = ArrayPool<PixelData>.Shared.Rent(width * 3);
        try
        {
            Span<PixelData> r0 = ring.AsSpan(0, width);
            Span<PixelData> r1 = ring.AsSpan(width, width);
            Span<PixelData> r2 = ring.AsSpan(width * 2, width);

            ConvolutionSimdHelper.GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0 - 1, out _).CopyTo(r0);
            ConvolutionSimdHelper.GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0, out _).CopyTo(r1);

            for (int y = y0; y < y1; y++)
            {
                ConvolutionSimdHelper.GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y + 1, out _).CopyTo(r2);
                Span<PixelData> dstRow = pixels.AsSpan(y * width, width);

                CombineMedian3x3Row(r0, r1, r2, dstRow, width, borderMode);

                Span<PixelData> tmp = r0;
                r0 = r1;
                r1 = r2;
                r2 = tmp;
            }
        }
        finally
        {
            ArrayPool<PixelData>.Shared.Return(ring);
        }
    }

    private static void CombineMedian3x3Row(
        ReadOnlySpan<PixelData> topRow,
        ReadOnlySpan<PixelData> midRow,
        ReadOnlySpan<PixelData> botRow,
        Span<PixelData> dstRow,
        int width,
        BorderMode borderMode)
    {
        ref byte topRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(topRow));
        ref byte midRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(midRow));
        ref byte botRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(botRow));
        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(dstRow));

        if (borderMode != BorderMode.Preserve)
        {
            WriteMedian3x3BorderPixel(topRow, midRow, botRow, dstRow, 0, width, borderMode);
            if (width > 1)
                WriteMedian3x3BorderPixel(topRow, midRow, botRow, dstRow, width - 1, width, borderMode);
        }

        int x = 1;
        int end = width - 1;

        if (Avx512BW.IsSupported && BitConverter.IsLittleEndian && end - x >= 16)
        {
            Vector512<byte> rgbMask = Vector512.Create(0x00FFFFFFu).AsByte();
            Vector512<byte> aMask = Vector512.Create(0xFF000000u).AsByte();
            int simdEnd = end - 16;

            for (; x <= simdEnd; x += 16)
            {
                nuint offset = (nuint)(x * 4);
                nuint leftOffset = offset - 4;
                nuint rightOffset = offset + 4;

                Vector512<byte> p0 = Vector512.LoadUnsafe(ref topRef, leftOffset);
                Vector512<byte> p1 = Vector512.LoadUnsafe(ref topRef, offset);
                Vector512<byte> p2 = Vector512.LoadUnsafe(ref topRef, rightOffset);

                Vector512<byte> p3 = Vector512.LoadUnsafe(ref midRef, leftOffset);
                Vector512<byte> orig = Vector512.LoadUnsafe(ref midRef, offset);
                Vector512<byte> p4 = orig;
                Vector512<byte> p5 = Vector512.LoadUnsafe(ref midRef, rightOffset);

                Vector512<byte> p6 = Vector512.LoadUnsafe(ref botRef, leftOffset);
                Vector512<byte> p7 = Vector512.LoadUnsafe(ref botRef, offset);
                Vector512<byte> p8 = Vector512.LoadUnsafe(ref botRef, rightOffset);

                Vector512<byte> med = Median9(p0, p1, p2, p3, p4, p5, p6, p7, p8);
                Vector512<byte> result = (med & rgbMask) | (orig & aMask);
                result.StoreUnsafe(ref dstRef, offset);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 8)
        {
            Vector256<byte> rgbMask = Vector256.Create(0x00FFFFFFu).AsByte();
            Vector256<byte> aMask = Vector256.Create(0xFF000000u).AsByte();
            int simdEnd = end - 8;

            for (; x <= simdEnd; x += 8)
            {
                nuint offset = (nuint)(x * 4);
                nuint leftOffset = offset - 4;
                nuint rightOffset = offset + 4;

                Vector256<byte> p0 = Vector256.LoadUnsafe(ref topRef, leftOffset);
                Vector256<byte> p1 = Vector256.LoadUnsafe(ref topRef, offset);
                Vector256<byte> p2 = Vector256.LoadUnsafe(ref topRef, rightOffset);

                Vector256<byte> p3 = Vector256.LoadUnsafe(ref midRef, leftOffset);
                Vector256<byte> orig = Vector256.LoadUnsafe(ref midRef, offset);
                Vector256<byte> p4 = orig;
                Vector256<byte> p5 = Vector256.LoadUnsafe(ref midRef, rightOffset);

                Vector256<byte> p6 = Vector256.LoadUnsafe(ref botRef, leftOffset);
                Vector256<byte> p7 = Vector256.LoadUnsafe(ref botRef, offset);
                Vector256<byte> p8 = Vector256.LoadUnsafe(ref botRef, rightOffset);

                Vector256<byte> med = Median9(p0, p1, p2, p3, p4, p5, p6, p7, p8);
                Vector256<byte> result = (med & rgbMask) | (orig & aMask);
                result.StoreUnsafe(ref dstRef, offset);
            }
        }

        for (; x < end; x++)
        {
            PixelData t0 = topRow[x - 1];
            PixelData t1 = topRow[x];
            PixelData t2 = topRow[x + 1];
            PixelData m0 = midRow[x - 1];
            PixelData m1 = midRow[x];
            PixelData m2 = midRow[x + 1];
            PixelData b0 = botRow[x - 1];
            PixelData b1 = botRow[x];
            PixelData b2 = botRow[x + 1];

            byte r = Median9(t0.R, t1.R, t2.R, m0.R, m1.R, m2.R, b0.R, b1.R, b2.R);
            byte g = Median9(t0.G, t1.G, t2.G, m0.G, m1.G, m2.G, b0.G, b1.G, b2.G);
            byte b = Median9(t0.B, t1.B, t2.B, m0.B, m1.B, m2.B, b0.B, b1.B, b2.B);

            dstRow[x] = new PixelData(r, g, b, m1.A);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteMedian3x3BorderPixel(
        ReadOnlySpan<PixelData> topRow,
        ReadOnlySpan<PixelData> midRow,
        ReadOnlySpan<PixelData> botRow,
        Span<PixelData> dstRow,
        int x,
        int width,
        BorderMode borderMode)
    {
        int lx = ConvolutionSimdHelper.MapCoordinate(x - 1, width, borderMode);
        int rx = ConvolutionSimdHelper.MapCoordinate(x + 1, width, borderMode);

        PixelData t0 = topRow[lx];
        PixelData t1 = topRow[x];
        PixelData t2 = topRow[rx];
        PixelData m0 = midRow[lx];
        PixelData m1 = midRow[x];
        PixelData m2 = midRow[rx];
        PixelData b0 = botRow[lx];
        PixelData b1 = botRow[x];
        PixelData b2 = botRow[rx];

        byte r = Median9(t0.R, t1.R, t2.R, m0.R, m1.R, m2.R, b0.R, b1.R, b2.R);
        byte g = Median9(t0.G, t1.G, t2.G, m0.G, m1.G, m2.G, b0.G, b1.G, b2.G);
        byte b = Median9(t0.B, t1.B, t2.B, m0.B, m1.B, m2.B, b0.B, b1.B, b2.B);

        dstRow[x] = new PixelData(r, g, b, m1.A);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<byte> Median9(
        Vector512<byte> p0, Vector512<byte> p1, Vector512<byte> p2,
        Vector512<byte> p3, Vector512<byte> p4, Vector512<byte> p5,
        Vector512<byte> p6, Vector512<byte> p7, Vector512<byte> p8)
    {
        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        SortPair(ref p0, ref p1);
        SortPair(ref p3, ref p4);
        SortPair(ref p6, ref p7);

        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        p3 = Vector512.Max(p0, p3);
        p6 = Vector512.Max(p3, p6);

        SortPair(ref p1, ref p4);
        p4 = Vector512.Min(p4, p7);
        p4 = Vector512.Max(p1, p4);

        p5 = Vector512.Min(p2, p5);
        p2 = Vector512.Min(p5, p8);

        SortPair(ref p6, ref p4);
        p4 = Vector512.Min(p4, p2);
        return Vector512.Max(p6, p4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> Median9(
        Vector256<byte> p0, Vector256<byte> p1, Vector256<byte> p2,
        Vector256<byte> p3, Vector256<byte> p4, Vector256<byte> p5,
        Vector256<byte> p6, Vector256<byte> p7, Vector256<byte> p8)
    {
        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        SortPair(ref p0, ref p1);
        SortPair(ref p3, ref p4);
        SortPair(ref p6, ref p7);

        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        p3 = Vector256.Max(p0, p3);
        p6 = Vector256.Max(p3, p6);

        SortPair(ref p1, ref p4);
        p4 = Vector256.Min(p4, p7);
        p4 = Vector256.Max(p1, p4);

        p5 = Vector256.Min(p2, p5);
        p2 = Vector256.Min(p5, p8);

        SortPair(ref p6, ref p4);
        p4 = Vector256.Min(p4, p2);
        return Vector256.Max(p6, p4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Median9(
        byte p0, byte p1, byte p2,
        byte p3, byte p4, byte p5,
        byte p6, byte p7, byte p8)
    {
        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        SortPair(ref p0, ref p1);
        SortPair(ref p3, ref p4);
        SortPair(ref p6, ref p7);

        SortPair(ref p1, ref p2);
        SortPair(ref p4, ref p5);
        SortPair(ref p7, ref p8);

        p3 = Math.Max(p0, p3);
        p6 = Math.Max(p3, p6);

        SortPair(ref p1, ref p4);
        p4 = Math.Min(p4, p7);
        p4 = Math.Max(p1, p4);

        p5 = Math.Min(p2, p5);
        p2 = Math.Min(p5, p8);

        SortPair(ref p6, ref p4);
        p4 = Math.Min(p4, p2);
        return Math.Max(p6, p4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortPair(ref Vector512<byte> a, ref Vector512<byte> b)
    {
        Vector512<byte> lo = Vector512.Min(a, b);
        Vector512<byte> hi = Vector512.Max(a, b);
        a = lo;
        b = hi;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortPair(ref Vector256<byte> a, ref Vector256<byte> b)
    {
        Vector256<byte> lo = Vector256.Min(a, b);
        Vector256<byte> hi = Vector256.Max(a, b);
        a = lo;
        b = hi;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortPair(ref byte a, ref byte b)
    {
        byte lo = Math.Min(a, b);
        byte hi = Math.Max(a, b);
        a = lo;
        b = hi;
    }

    private static void ApplyCtmf(PixelData[] pixels, int width, int height, int kernelSize, BorderMode borderMode)
    {
        int radius = kernelSize / 2;

        var (bandCount, seams, bottomTail, tailStartRow) = ConvolutionSimdHelper.PrepareBands(
            pixels,
            width,
            height,
            radius,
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
                ProcessCtmfBand(pixels, null, bottomTail, tailStartRow, width, height, kernelSize, radius, borderMode, bandIndex: 0, bandCount: 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    ConvolutionSimdHelper.GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessCtmfBand(pixels, seams, bottomTail, tailStartRow, width, height, kernelSize, radius, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ConvolutionSimdHelper.ReturnBands(seams, bottomTail);
        }
    }

    private static void ProcessCtmfBand(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int kernelSize,
        int radius,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        bool includeBorders = borderMode != BorderMode.Preserve;
        int xLoopStart = includeBorders ? 0 : radius;
        int xLoopEnd = includeBorders ? width : width - radius;
        int maxStripOutCols = MaxStripCols - 2 * radius;
        int totalOutCols = xLoopEnd - xLoopStart;
        int firstStripCols = Math.Min(MaxStripCols, totalOutCols + 2 * radius);
        int fineLen = firstStripCols * 256;
        int coarseLen = firstStripCols * 16;
        int medianRank = (kernelSize * kernelSize) / 2;
        int bandRows = y1 - y0;
        bool needsHalos = totalOutCols > maxStripOutCols;
        int haloLen = needsHalos ? bandRows * radius : 0;

        // Rent per-channel fine (<= 32,768 ushorts = 64 KB each) and coarse (<= 2,048 ushorts = 4 KB each) arrays to guarantee zero LOH allocations.
        ushort[]? colFineR = null;
        ushort[]? colFineG = null;
        ushort[]? colFineB = null;
        ushort[]? colCoarseR = null;
        ushort[]? colCoarseG = null;
        ushort[]? colCoarseB = null;
        PixelData[]? rowRing = null;
        PixelData[]? curLeftHaloArr = null;
        PixelData[]? nextLeftHaloArr = null;

        try
        {
            colFineR = ArrayPool<ushort>.Shared.Rent(fineLen);
            colFineG = ArrayPool<ushort>.Shared.Rent(fineLen);
            colFineB = ArrayPool<ushort>.Shared.Rent(fineLen);
            colCoarseR = ArrayPool<ushort>.Shared.Rent(coarseLen);
            colCoarseG = ArrayPool<ushort>.Shared.Rent(coarseLen);
            colCoarseB = ArrayPool<ushort>.Shared.Rent(coarseLen);

            // Ring buffer of kernelSize rows (1 strip wide) so in-place writes to pixels[y] never corrupt future rows' source reads.
            rowRing = ArrayPool<PixelData>.Shared.Rent(kernelSize * firstStripCols);
            // Saves the rightmost `radius` source pixels of the current strip for rows [y0, y1) before in-place writes overwrite them,
            // so the next horizontal strip's left border reads unmodified source pixels.
            if (needsHalos)
            {
                curLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
                nextLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
            }
            Span<ushort> winFineR = stackalloc ushort[256];
            Span<ushort> winFineG = stackalloc ushort[256];
            Span<ushort> winFineB = stackalloc ushort[256];
            Span<ushort> winCoarseR = stackalloc ushort[16];
            Span<ushort> winCoarseG = stackalloc ushort[16];
            Span<ushort> winCoarseB = stackalloc ushort[16];
            Span<int> fineUpdatedR = stackalloc int[16];
            Span<int> fineUpdatedG = stackalloc int[16];
            Span<int> fineUpdatedB = stackalloc int[16];
            Span<PixelData> scratchBuffer = MemoryMarshal.Cast<uint, PixelData>(stackalloc uint[MaxStripCols]);

            for (int xOutStart = xLoopStart; xOutStart < xLoopEnd; xOutStart += maxStripOutCols)
            {
                int xOutEnd = Math.Min(xOutStart + maxStripOutCols, xLoopEnd);
                int stripOutCols = xOutEnd - xOutStart;
                int stripCols = stripOutCols + 2 * radius;
                bool hasPrevStrip = xOutStart > xLoopStart;
                bool hasNextStrip = xOutEnd < xLoopEnd;
                int stripFineLen = stripCols * 256;
                int stripCoarseLen = stripCols * 16;

                Span<PixelData> curLeftHalo = curLeftHaloArr is not null ? curLeftHaloArr.AsSpan(0, haloLen) : default;
                Span<PixelData> nextLeftHalo = nextLeftHaloArr is not null ? nextLeftHaloArr.AsSpan(0, haloLen) : default;

                colFineR.AsSpan(0, stripFineLen).Clear();
                colFineG.AsSpan(0, stripFineLen).Clear();
                colFineB.AsSpan(0, stripFineLen).Clear();
                colCoarseR.AsSpan(0, stripCoarseLen).Clear();
                colCoarseG.AsSpan(0, stripCoarseLen).Clear();
                colCoarseB.AsSpan(0, stripCoarseLen).Clear();

                // Populate initial kernelSize rows [y0 - radius .. y0 + radius] into ring and column histograms.
                for (int ky = 0; ky < kernelSize; ky++)
                {
                    int srcY = y0 - radius + ky;
                    Span<PixelData> ringSlot = rowRing.AsSpan(ky * stripCols, stripCols);
                    LoadStripSourceRow(
                        pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1,
                        srcY, xOutStart, stripOutCols, hasPrevStrip, curLeftHalo, ringSlot);

                    AddRowToColumnHistograms(ringSlot, stripCols, colFineR, colFineG, colFineB, colCoarseR, colCoarseG, colCoarseB);
                }

                int oldestRingIdx = 0;
                Span<PixelData> scratchRow = scratchBuffer.Slice(0, stripCols);

                for (int y = y0; y < y1; y++)
                {
                    if (y > y0)
                    {
                        Span<PixelData> oldestSlot = rowRing.AsSpan(oldestRingIdx * stripCols, stripCols);
                        LoadStripSourceRow(
                            pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1,
                            y + radius, xOutStart, stripOutCols, hasPrevStrip, curLeftHalo, scratchRow);

                        UpdateColumnHistograms(scratchRow, oldestSlot, stripCols, colFineR, colFineG, colFineB, colCoarseR, colCoarseG, colCoarseB);
                        scratchRow.CopyTo(oldestSlot);

                        oldestRingIdx++;
                        if (oldestRingIdx == kernelSize)
                            oldestRingIdx = 0;
                    }

                    // Initialize window coarse histograms for cCenter = radius (columns 0 .. 2*radius).
                    winCoarseR.Clear();
                    winCoarseG.Clear();
                    winCoarseB.Clear();
                    fineUpdatedR.Fill(-1);
                    fineUpdatedG.Fill(-1);
                    fineUpdatedB.Fill(-1);

                    InitWindowCoarse(colCoarseR, kernelSize, winCoarseR);
                    InitWindowCoarse(colCoarseG, kernelSize, winCoarseG);
                    InitWindowCoarse(colCoarseB, kernelSize, winCoarseB);

                    if (hasNextStrip)
                    {
                        pixels.AsSpan(y * width + xOutEnd - radius, radius)
                            .CopyTo(nextLeftHalo.Slice((y - y0) * radius, radius));
                    }

                    Span<PixelData> dstRow = pixels.AsSpan(y * width, width);

                    for (int i = 0; i < stripOutCols; i++)
                    {
                        int cCenter = radius + i;
                        if (i > 0)
                        {
                            SlideWindowCoarse(colCoarseR, cCenter + radius, cCenter - radius - 1, winCoarseR);
                            SlideWindowCoarse(colCoarseG, cCenter + radius, cCenter - radius - 1, winCoarseG);
                            SlideWindowCoarse(colCoarseB, cCenter + radius, cCenter - radius - 1, winCoarseB);
                        }

                        byte medR = FindMedianCtmf(colFineR, winCoarseR, winFineR, fineUpdatedR, cCenter, radius, kernelSize, medianRank);
                        byte medG = FindMedianCtmf(colFineG, winCoarseG, winFineG, fineUpdatedG, cCenter, radius, kernelSize, medianRank);
                        byte medB = FindMedianCtmf(colFineB, winCoarseB, winFineB, fineUpdatedB, cCenter, radius, kernelSize, medianRank);

                        int dstX = xOutStart + i;
                        dstRow[dstX] = new PixelData(medR, medG, medB, dstRow[dstX].A);
                    }
                }

                (curLeftHaloArr, nextLeftHaloArr) = (nextLeftHaloArr, curLeftHaloArr);
            }
        }
        finally
        {
            if (curLeftHaloArr != null)
                ArrayPool<PixelData>.Shared.Return(curLeftHaloArr);
            if (nextLeftHaloArr != null)
                ArrayPool<PixelData>.Shared.Return(nextLeftHaloArr);
            if (rowRing != null)
                ArrayPool<PixelData>.Shared.Return(rowRing);
            if (colCoarseB != null)
                ArrayPool<ushort>.Shared.Return(colCoarseB);
            if (colCoarseG != null)
                ArrayPool<ushort>.Shared.Return(colCoarseG);
            if (colCoarseR != null)
                ArrayPool<ushort>.Shared.Return(colCoarseR);
            if (colFineB != null)
                ArrayPool<ushort>.Shared.Return(colFineB);
            if (colFineG != null)
                ArrayPool<ushort>.Shared.Return(colFineG);
            if (colFineR != null)
                ArrayPool<ushort>.Shared.Return(colFineR);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LoadStripSourceRow(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int radius,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1,
        int srcY,
        int xOutStart,
        int stripOutCols,
        bool hasPrevStrip,
        ReadOnlySpan<PixelData> curLeftHalo,
        Span<PixelData> dst)
    {
        ReadOnlySpan<PixelData> srcRow = ConvolutionSimdHelper.GetSourceRow(
            pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out int mappedY);

        ConvolutionSimdHelper.FillStripTempRow(
            srcRow,
            mappedY,
            y0,
            y1,
            xOutStart,
            stripOutCols,
            width,
            radius,
            borderMode,
            hasPrevStrip,
            curLeftHalo,
            dst);
    }

    private static void AddRowToColumnHistograms(
        ReadOnlySpan<PixelData> row,
        int stripCols,
        ushort[] colFineR,
        ushort[] colFineG,
        ushort[] colFineB,
        ushort[] colCoarseR,
        ushort[] colCoarseG,
        ushort[] colCoarseB)
    {
        for (int c = 0; c < stripCols; c++)
        {
            PixelData px = row[c];
            int fineBase = c << 8;
            int coarseBase = c << 4;

            colFineR[fineBase + px.R]++;
            colCoarseR[coarseBase + (px.R >> 4)]++;

            colFineG[fineBase + px.G]++;
            colCoarseG[coarseBase + (px.G >> 4)]++;

            colFineB[fineBase + px.B]++;
            colCoarseB[coarseBase + (px.B >> 4)]++;
        }
    }

    private static void UpdateColumnHistograms(
        ReadOnlySpan<PixelData> addRow,
        ReadOnlySpan<PixelData> subRow,
        int stripCols,
        ushort[] colFineR,
        ushort[] colFineG,
        ushort[] colFineB,
        ushort[] colCoarseR,
        ushort[] colCoarseG,
        ushort[] colCoarseB)
    {
        for (int c = 0; c < stripCols; c++)
        {
            PixelData addPx = addRow[c];
            PixelData subPx = subRow[c];
            int fineBase = c << 8;
            int coarseBase = c << 4;

            if (addPx.R != subPx.R)
            {
                colFineR[fineBase + addPx.R]++;
                colFineR[fineBase + subPx.R]--;
                colCoarseR[coarseBase + (addPx.R >> 4)]++;
                colCoarseR[coarseBase + (subPx.R >> 4)]--;
            }

            if (addPx.G != subPx.G)
            {
                colFineG[fineBase + addPx.G]++;
                colFineG[fineBase + subPx.G]--;
                colCoarseG[coarseBase + (addPx.G >> 4)]++;
                colCoarseG[coarseBase + (subPx.G >> 4)]--;
            }

            if (addPx.B != subPx.B)
            {
                colFineB[fineBase + addPx.B]++;
                colFineB[fineBase + subPx.B]--;
                colCoarseB[coarseBase + (addPx.B >> 4)]++;
                colCoarseB[coarseBase + (subPx.B >> 4)]--;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InitWindowCoarse(ushort[] colCoarse, int kernelSize, Span<ushort> winCoarse)
    {
        ref ushort colRef = ref MemoryMarshal.GetArrayDataReference(colCoarse);
        ref ushort winRef = ref MemoryMarshal.GetReference(winCoarse);

        if (Vector256.IsHardwareAccelerated)
        {
            Vector256<ushort> acc = Vector256<ushort>.Zero;
            for (int c = 0; c < kernelSize; c++)
            {
                acc += Vector256.LoadUnsafe(ref colRef, (nuint)(c << 4));
            }
            acc.StoreUnsafe(ref winRef);
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            Vector128<ushort> acc0 = Vector128<ushort>.Zero;
            Vector128<ushort> acc1 = Vector128<ushort>.Zero;
            for (int c = 0; c < kernelSize; c++)
            {
                nuint baseIdx = (nuint)(c << 4);
                acc0 += Vector128.LoadUnsafe(ref colRef, baseIdx);
                acc1 += Vector128.LoadUnsafe(ref colRef, baseIdx + 8);
            }
            acc0.StoreUnsafe(ref winRef);
            acc1.StoreUnsafe(ref winRef, 8);
        }
        else
        {
            for (int c = 0; c < kernelSize; c++)
            {
                int baseIdx = c << 4;
                for (int b = 0; b < 16; b++)
                    winCoarse[b] += colCoarse[baseIdx + b];
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SlideWindowCoarse(ushort[] colCoarse, int addCol, int subCol, Span<ushort> winCoarse)
    {
        ref ushort colRef = ref MemoryMarshal.GetArrayDataReference(colCoarse);
        ref ushort winRef = ref MemoryMarshal.GetReference(winCoarse);

        if (Vector256.IsHardwareAccelerated)
        {
            Vector256<ushort> win = Vector256.LoadUnsafe(ref winRef);
            Vector256<ushort> add = Vector256.LoadUnsafe(ref colRef, (nuint)(addCol << 4));
            Vector256<ushort> sub = Vector256.LoadUnsafe(ref colRef, (nuint)(subCol << 4));
            (win + add - sub).StoreUnsafe(ref winRef);
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            nuint addBase = (nuint)(addCol << 4);
            nuint subBase = (nuint)(subCol << 4);

            Vector128<ushort> win0 = Vector128.LoadUnsafe(ref winRef);
            Vector128<ushort> add0 = Vector128.LoadUnsafe(ref colRef, addBase);
            Vector128<ushort> sub0 = Vector128.LoadUnsafe(ref colRef, subBase);
            (win0 + add0 - sub0).StoreUnsafe(ref winRef);

            Vector128<ushort> win1 = Vector128.LoadUnsafe(ref winRef, 8);
            Vector128<ushort> add1 = Vector128.LoadUnsafe(ref colRef, addBase + 8);
            Vector128<ushort> sub1 = Vector128.LoadUnsafe(ref colRef, subBase + 8);
            (win1 + add1 - sub1).StoreUnsafe(ref winRef, 8);
        }
        else
        {
            int addBase = addCol << 4;
            int subBase = subCol << 4;
            for (int b = 0; b < 16; b++)
                winCoarse[b] = (ushort)(winCoarse[b] + colCoarse[addBase + b] - colCoarse[subBase + b]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte FindMedianCtmf(
        ushort[] colFine,
        ReadOnlySpan<ushort> winCoarse,
        Span<ushort> winFine,
        Span<int> fineUpdated,
        int cCenter,
        int radius,
        int kernelSize,
        int medianRank)
    {
        int sum = 0;
        int coarseBin = 0;
        for (; coarseBin < 15; coarseBin++)
        {
            int nextSum = sum + winCoarse[coarseBin];
            if (nextSum > medianRank)
                break;
            sum = nextSum;
        }

        int prev = fineUpdated[coarseBin];
        if (prev != cCenter)
        {
            SyncFineBin(colFine, winFine, coarseBin, prev, cCenter, radius, kernelSize);
            fineUpdated[coarseBin] = cCenter;
        }

        int fineBase = coarseBin << 4;
        for (int i = 0; i < 15; i++)
        {
            sum += winFine[fineBase + i];
            if (sum > medianRank)
                return (byte)(fineBase + i);
        }

        return (byte)(fineBase + 15);
    }

    private static void SyncFineBin(
        ushort[] colFine,
        Span<ushort> winFine,
        int coarseBin,
        int prev,
        int cCenter,
        int radius,
        int kernelSize)
    {
        int binOffset = coarseBin << 4;
        ref ushort colRef = ref MemoryMarshal.GetArrayDataReference(colFine);
        ref ushort winRef = ref MemoryMarshal.GetReference(winFine);

        if (prev < 0 || cCenter - prev >= kernelSize)
        {
            int cStart = cCenter - radius;
            int cEnd = cCenter + radius;

            if (Vector256.IsHardwareAccelerated)
            {
                Vector256<ushort> acc = Vector256<ushort>.Zero;
                for (int c = cStart; c <= cEnd; c++)
                    acc += Vector256.LoadUnsafe(ref colRef, (nuint)((c << 8) + binOffset));
                acc.StoreUnsafe(ref winRef, (nuint)binOffset);
            }
            else if (Vector128.IsHardwareAccelerated)
            {
                Vector128<ushort> acc0 = Vector128<ushort>.Zero;
                Vector128<ushort> acc1 = Vector128<ushort>.Zero;
                for (int c = cStart; c <= cEnd; c++)
                {
                    nuint idx = (nuint)((c << 8) + binOffset);
                    acc0 += Vector128.LoadUnsafe(ref colRef, idx);
                    acc1 += Vector128.LoadUnsafe(ref colRef, idx + 8);
                }
                acc0.StoreUnsafe(ref winRef, (nuint)binOffset);
                acc1.StoreUnsafe(ref winRef, (nuint)(binOffset + 8));
            }
            else
            {
                for (int i = 0; i < 16; i++)
                {
                    ushort s = 0;
                    for (int c = cStart; c <= cEnd; c++)
                        s += colFine[(c << 8) + binOffset + i];
                    winFine[binOffset + i] = s;
                }
            }
        }
        else
        {
            if (Vector256.IsHardwareAccelerated)
            {
                Vector256<ushort> acc = Vector256.LoadUnsafe(ref winRef, (nuint)binOffset);
                for (int k = prev + 1; k <= cCenter; k++)
                {
                    acc += Vector256.LoadUnsafe(ref colRef, (nuint)(((k + radius) << 8) + binOffset));
                    acc -= Vector256.LoadUnsafe(ref colRef, (nuint)(((k - radius - 1) << 8) + binOffset));
                }
                acc.StoreUnsafe(ref winRef, (nuint)binOffset);
            }
            else if (Vector128.IsHardwareAccelerated)
            {
                Vector128<ushort> acc0 = Vector128.LoadUnsafe(ref winRef, (nuint)binOffset);
                Vector128<ushort> acc1 = Vector128.LoadUnsafe(ref winRef, (nuint)(binOffset + 8));
                for (int k = prev + 1; k <= cCenter; k++)
                {
                    nuint addIdx = (nuint)(((k + radius) << 8) + binOffset);
                    nuint subIdx = (nuint)(((k - radius - 1) << 8) + binOffset);
                    acc0 = acc0 + Vector128.LoadUnsafe(ref colRef, addIdx) - Vector128.LoadUnsafe(ref colRef, subIdx);
                    acc1 = acc1 + Vector128.LoadUnsafe(ref colRef, addIdx + 8) - Vector128.LoadUnsafe(ref colRef, subIdx + 8);
                }
                acc0.StoreUnsafe(ref winRef, (nuint)binOffset);
                acc1.StoreUnsafe(ref winRef, (nuint)(binOffset + 8));
            }
            else
            {
                for (int k = prev + 1; k <= cCenter; k++)
                {
                    int addBase = ((k + radius) << 8) + binOffset;
                    int subBase = ((k - radius - 1) << 8) + binOffset;
                    for (int i = 0; i < 16; i++)
                        winFine[binOffset + i] = (ushort)(winFine[binOffset + i] + colFine[addBase + i] - colFine[subBase + i]);
                }
            }
        }
    }
}
