using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using PixelSimd.Internal;

namespace PixelSimd.Filters;

/// <summary>
/// Applies a SIMD-accelerated edge-preserving bilateral filter (Tomasi &amp; Manduchi, 1998) in place while preserving alpha.
/// </summary>
/// <remarks>
/// <para>
/// Spatial weights follow <c>exp(-(dx² + dy²) / (2 * SigmaSpace²))</c> over a <c>KernelSize × KernelSize</c> neighborhood.
/// </para>
/// <para>
/// Range weights use a joint mean L1 RGB intensity distance <c>Δ = (|R_q - R_p| + |G_q - G_p| + |B_q - B_p|) / 3</c>
/// with <c>w_r = exp(-Δ² / (2 * SigmaRange²))</c>, avoiding chromatic fringing on color edges while matching per-channel
/// intensity units on grayscale images. SIMD paths evaluate <c>w_s · w_r</c> in registers via base-2 exponential reduction
/// (zero LUT gathers and zero <c>unsafe</c> code), while the scalar fallback uses a precomputed 766-entry lookup table.
/// </para>
/// </remarks>
public sealed class BilateralFilter : IFilter
{
    private const int MinKernelSize = 3;
    private const int MaxKernelSize = 31;
    private const int RangeLutLength = 3 * 255 + 1; // 766 entries for s = |dR| + |dG| + |dB| in [0, 765]
    private const double Log2E = 1.44269504088896340736;

    private readonly float[] _spatialWeights;
    private readonly float[] _spatialLog2;
    private readonly float[] _rangeLut;
    private readonly float _negRangeLog2Scale;

    /// <summary>
    /// Gets the odd neighborhood kernel dimension in [3, 31].
    /// </summary>
    public int KernelSize { get; }

    /// <summary>
    /// Gets the spatial Gaussian standard deviation in pixels (<c>σ_s &gt; 0</c>).
    /// </summary>
    public double SigmaSpace { get; }

    /// <summary>
    /// Gets the range Gaussian standard deviation in [0, 255] intensity units (<c>σ_r &gt; 0</c>).
    /// </summary>
    public double SigmaRange { get; }

    /// <summary>
    /// Gets how out-of-bounds pixels are handled at image borders.
    /// </summary>
    public BorderMode BorderMode { get; }

    /// <summary>
    /// Initializes a new <see cref="BilateralFilter"/> with the specified kernel size, spatial/range sigmas, and border mode.
    /// </summary>
    /// <param name="kernelSize">Odd kernel dimension in [3, 31]. Defaults to 5.</param>
    /// <param name="sigmaSpace">Finite positive spatial standard deviation in pixels. Defaults to 1.5.</param>
    /// <param name="sigmaRange">Finite positive range standard deviation in [0, 255] intensity units. Defaults to 35.0.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="kernelSize"/> is even or outside [3, 31],
    /// <paramref name="sigmaSpace"/> or <paramref name="sigmaRange"/> is not finite and positive,
    /// or <paramref name="borderMode"/> is invalid.
    /// </exception>
    public BilateralFilter(
        int kernelSize = 5,
        double sigmaSpace = 1.5,
        double sigmaRange = 35.0,
        BorderMode borderMode = BorderMode.Clamp)
    {
        if (kernelSize < MinKernelSize || kernelSize > MaxKernelSize || (kernelSize & 1) == 0)
            throw new ArgumentOutOfRangeException(nameof(kernelSize), kernelSize, "KernelSize must be an odd integer in [3, 31].");
        if (!double.IsFinite(sigmaSpace) || sigmaSpace <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(sigmaSpace), sigmaSpace, "SigmaSpace must be a finite positive number.");
        if (!double.IsFinite(sigmaRange) || sigmaRange <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(sigmaRange), sigmaRange, "SigmaRange must be a finite positive number.");

        BorderMode = ConvolutionSimdHelper.ValidateBorderMode(borderMode);
        KernelSize = kernelSize;
        SigmaSpace = sigmaSpace;
        SigmaRange = sigmaRange;

        _spatialWeights = BuildSpatialWeights(kernelSize, sigmaSpace);
        _spatialLog2 = BuildSpatialLog2(kernelSize, sigmaSpace);
        _rangeLut = BuildRangeLut(sigmaRange);

        double invThreeSigma = 1.0 / (3.0 * sigmaRange);
        _negRangeLog2Scale = (float)(-Math.Min(0.5 * Log2E * invThreeSigma * invThreeSigma, 127.0));
    }

    /// <summary>
    /// Creates a <see cref="BilateralFilter"/> with a kernel size automatically derived from <paramref name="sigmaSpace"/>
    /// using <c>k = 2 * ceil(2 * sigmaSpace) + 1</c>, clamped to [3, 31].
    /// </summary>
    /// <param name="sigmaSpace">Finite positive spatial standard deviation in pixels.</param>
    /// <param name="sigmaRange">Finite positive range standard deviation in [0, 255] intensity units.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>A configured <see cref="BilateralFilter"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="sigmaSpace"/> or <paramref name="sigmaRange"/> is not finite and positive,
    /// or <paramref name="borderMode"/> is invalid.
    /// </exception>
    public static BilateralFilter FromSigmas(
        double sigmaSpace,
        double sigmaRange,
        BorderMode borderMode = BorderMode.Clamp)
    {
        if (!double.IsFinite(sigmaSpace) || sigmaSpace <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(sigmaSpace), sigmaSpace, "SigmaSpace must be a finite positive number.");
        if (!double.IsFinite(sigmaRange) || sigmaRange <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(sigmaRange), sigmaRange, "SigmaRange must be a finite positive number.");
        ConvolutionSimdHelper.ValidateBorderMode(borderMode);

        double ceilTwoSigma = Math.Ceiling(2.0 * sigmaSpace);
        int kernelSize = ceilTwoSigma >= 15.0
            ? MaxKernelSize
            : Math.Clamp(2 * (int)ceilTwoSigma + 1, MinKernelSize, MaxKernelSize);

        return new BilateralFilter(kernelSize, sigmaSpace, sigmaRange, borderMode);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        int width = buffer.Width;
        int height = buffer.Height;
        PixelData[] pixels = buffer.Pixels;
        int kernelSize = KernelSize;
        int radius = kernelSize / 2;
        BorderMode borderMode = BorderMode;

        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return;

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
                ProcessBand(
                    pixels,
                    seams: null,
                    bottomTail,
                    tailStartRow,
                    width,
                    height,
                    kernelSize,
                    radius,
                    _spatialWeights,
                    _spatialLog2,
                    _rangeLut,
                    _negRangeLog2Scale,
                    borderMode,
                    bandIndex: 0,
                    bandCount: 1,
                    interiorStart,
                    interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    ConvolutionSimdHelper.GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessBand(
                        pixels,
                        seams,
                        bottomTail,
                        tailStartRow,
                        width,
                        height,
                        kernelSize,
                        radius,
                        _spatialWeights,
                        _spatialLog2,
                        _rangeLut,
                        _negRangeLog2Scale,
                        borderMode,
                        bandIndex,
                        bandCount,
                        y0,
                        y1);
                });
            }
        }
        finally
        {
            ConvolutionSimdHelper.ReturnBands(seams, bottomTail);
        }
    }

    private static float[] BuildSpatialWeights(int kernelSize, double sigmaSpace)
    {
        int radius = kernelSize / 2;
        var weights = new float[kernelSize * kernelSize];
        double denom = 2.0 * sigmaSpace * sigmaSpace;

        for (int dy = -radius; dy <= radius; dy++)
        {
            int rowBase = (dy + radius) * kernelSize;
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx == 0 && dy == 0)
                {
                    weights[rowBase + radius] = 1.0f;
                }
                else
                {
                    double distSq = dx * dx + dy * dy;
                    weights[rowBase + dx + radius] = denom == 0.0 ? 0.0f : (float)Math.Exp(-distSq / denom);
                }
            }
        }

        return weights;
    }

    private static float[] BuildSpatialLog2(int kernelSize, double sigmaSpace)
    {
        int radius = kernelSize / 2;
        var log2Weights = new float[kernelSize * kernelSize];
        double invSigma = 1.0 / sigmaSpace;

        for (int dy = -radius; dy <= radius; dy++)
        {
            int rowBase = (dy + radius) * kernelSize;
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx == 0 && dy == 0)
                {
                    log2Weights[rowBase + radius] = 0.0f;
                }
                else
                {
                    double scaled = Math.Min(0.5 * Log2E * (dx * dx + dy * dy) * invSigma * invSigma, 126.0);
                    log2Weights[rowBase + dx + radius] = (float)(-scaled);
                }
            }
        }

        return log2Weights;
    }

    private static float[] BuildRangeLut(double sigmaRange)
    {
        var lut = new float[RangeLutLength];
        lut[0] = 1.0f;
        double invThreeSigma = 1.0 / (3.0 * sigmaRange);

        for (int s = 1; s < RangeLutLength; s++)
        {
            double normalized = s * invThreeSigma;
            lut[s] = (float)Math.Exp(-0.5 * normalized * normalized);
        }

        return lut;
    }

    private static void ProcessBand(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int kernelSize,
        int radius,
        float[] spatialWeights,
        float[] spatialLog2,
        float[] rangeLut,
        float negRangeLog2Scale,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        int paddedWidth = width + 2 * radius;
        int rowStride = (paddedWidth + 15) & ~15;
        if ((rowStride & 4095) == 0)
            rowStride += 64;

        int planeSize = kernelSize * rowStride;
        byte[] ring = ArrayPool<byte>.Shared.Rent(planeSize * 3);

        try
        {
            Span<byte> rPlane = ring.AsSpan(0, planeSize);
            Span<byte> gPlane = ring.AsSpan(planeSize, planeSize);
            Span<byte> bPlane = ring.AsSpan(planeSize * 2, planeSize);

            for (int i = 0; i < kernelSize - 1; i++)
            {
                int srcY = y0 - radius + i;
                var srcRow = ConvolutionSimdHelper.GetSourceRow(
                    pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out _);
                int slotOffset = i * rowStride;
                UnpackPaddedRow(
                    srcRow,
                    rPlane.Slice(slotOffset, paddedWidth),
                    gPlane.Slice(slotOffset, paddedWidth),
                    bPlane.Slice(slotOffset, paddedWidth),
                    width,
                    radius,
                    borderMode);
            }

            int nextSlot = kernelSize - 1;
            int centerSlot = radius;
            int xStart = borderMode == BorderMode.Preserve ? radius : 0;
            int xEnd = borderMode == BorderMode.Preserve ? width - radius : width;
            int count = xEnd - xStart;

            Span<int> rowOffsets = stackalloc int[kernelSize];

            for (int y = y0; y < y1; y++)
            {
                var srcRow = ConvolutionSimdHelper.GetSourceRow(
                    pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, y + radius, out _);
                int nextOffset = nextSlot * rowStride;
                UnpackPaddedRow(
                    srcRow,
                    rPlane.Slice(nextOffset, paddedWidth),
                    gPlane.Slice(nextOffset, paddedWidth),
                    bPlane.Slice(nextOffset, paddedWidth),
                    width,
                    radius,
                    borderMode);

                int slot = centerSlot - radius;
                if (slot < 0)
                    slot += kernelSize;

                for (int ky = 0; ky < kernelSize; ky++)
                {
                    rowOffsets[ky] = slot * rowStride;
                    slot++;
                    if (slot == kernelSize)
                        slot = 0;
                }

                ProcessRow(
                    rPlane,
                    gPlane,
                    bPlane,
                    rowOffsets,
                    centerSlot * rowStride,
                    kernelSize,
                    radius,
                    xStart,
                    count,
                    spatialWeights,
                    spatialLog2,
                    rangeLut,
                    negRangeLog2Scale,
                    pixels.AsSpan(y * width + xStart, count));

                nextSlot++;
                if (nextSlot == kernelSize)
                    nextSlot = 0;

                centerSlot++;
                if (centerSlot == kernelSize)
                    centerSlot = 0;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(ring);
        }
    }

    private static void UnpackPaddedRow(
        ReadOnlySpan<PixelData> srcRow,
        Span<byte> rDst,
        Span<byte> gDst,
        Span<byte> bDst,
        int width,
        int radius,
        BorderMode borderMode)
    {
        for (int x = 0; x < width; x++)
        {
            PixelData p = srcRow[x];
            int dstIdx = radius + x;
            rDst[dstIdx] = p.R;
            gDst[dstIdx] = p.G;
            bDst[dstIdx] = p.B;
        }

        if (borderMode != BorderMode.Preserve)
        {
            for (int i = 0; i < radius; i++)
            {
                int leftIdx = ConvolutionSimdHelper.MapCoordinate(i - radius, width, borderMode);
                PixelData leftPixel = srcRow[leftIdx];
                rDst[i] = leftPixel.R;
                gDst[i] = leftPixel.G;
                bDst[i] = leftPixel.B;

                int rightIdx = ConvolutionSimdHelper.MapCoordinate(width + i, width, borderMode);
                PixelData rightPixel = srcRow[rightIdx];
                int dstRight = radius + width + i;
                rDst[dstRight] = rightPixel.R;
                gDst[dstRight] = rightPixel.G;
                bDst[dstRight] = rightPixel.B;
            }
        }
    }

    private static void ProcessRow(
        ReadOnlySpan<byte> rPlane,
        ReadOnlySpan<byte> gPlane,
        ReadOnlySpan<byte> bPlane,
        ReadOnlySpan<int> rowOffsets,
        int centerRowOffset,
        int kernelSize,
        int radius,
        int xStart,
        int count,
        float[] spatialWeights,
        float[] spatialLog2,
        float[] rangeLut,
        float negRangeLog2Scale,
        Span<PixelData> dstPixels)
    {
        ref byte rBase = ref MemoryMarshal.GetReference(rPlane);
        ref byte gBase = ref MemoryMarshal.GetReference(gPlane);
        ref byte bBase = ref MemoryMarshal.GetReference(bPlane);
        ref int offRef = ref MemoryMarshal.GetReference(rowOffsets);
        ref float swRef = ref MemoryMarshal.GetArrayDataReference(spatialWeights);
        ref float sLog2Ref = ref MemoryMarshal.GetArrayDataReference(spatialLog2);
        ref float lutRef = ref MemoryMarshal.GetArrayDataReference(rangeLut);
        Span<uint> dstUints = MemoryMarshal.Cast<PixelData, uint>(dstPixels);
        ref uint dstUintRef = ref MemoryMarshal.GetReference(dstUints);

        int i = 0;

        if (Avx512F.IsSupported && BitConverter.IsLittleEndian && count - i >= 16)
        {
            var one = Vector512<float>.One;
            var half = Vector512.Create(0.5f);
            var zero = Vector512<float>.Zero;
            var max255 = Vector512.Create(255.0f);
            var alphaMask = Vector512.Create(0xFF000000u);
            var rangeScale = Vector512.Create(negRangeLog2Scale);
            int simdEnd = count - 16;

            for (; i <= simdEnd; i += 16)
            {
                int centerCol = xStart + i + radius;
                int centerOff = centerRowOffset + centerCol;

                Vector512<int> rP = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref rBase, (nuint)centerOff));
                Vector512<int> gP = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref gBase, (nuint)centerOff));
                Vector512<int> bP = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref bBase, (nuint)centerOff));

                Vector512<float> sumR = Vector512.ConvertToSingle(rP);
                Vector512<float> sumG = Vector512.ConvertToSingle(gP);
                Vector512<float> sumB = Vector512.ConvertToSingle(bP);
                Vector512<float> sumW = one;

                int planeColBase = xStart + i;

                for (int ky = 0; ky < radius; ky++)
                {
                    int qRowBase = Unsafe.Add(ref offRef, ky) + planeColBase;
                    int swRowBase = ky * kernelSize;
                    for (int kx = 0; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx512(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector512.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                {
                    int qRowBase = Unsafe.Add(ref offRef, radius) + planeColBase;
                    int swRowBase = radius * kernelSize;
                    for (int kx = 0; kx < radius; kx++)
                    {
                        AccumulateTapAvx512(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector512.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                    for (int kx = radius + 1; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx512(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector512.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                for (int ky = radius + 1; ky < kernelSize; ky++)
                {
                    int qRowBase = Unsafe.Add(ref offRef, ky) + planeColBase;
                    int swRowBase = ky * kernelSize;
                    for (int kx = 0; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx512(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector512.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                Vector512<float> invW = one / sumW;
                Vector512<int> rOut = Avx512F.ConvertToVector512Int32WithTruncation(Vector512.Min(Vector512.Max(Avx512F.FusedMultiplyAdd(sumR, invW, half), zero), max255));
                Vector512<int> gOut = Avx512F.ConvertToVector512Int32WithTruncation(Vector512.Min(Vector512.Max(Avx512F.FusedMultiplyAdd(sumG, invW, half), zero), max255));
                Vector512<int> bOut = Avx512F.ConvertToVector512Int32WithTruncation(Vector512.Min(Vector512.Max(Avx512F.FusedMultiplyAdd(sumB, invW, half), zero), max255));

                Vector512<uint> orig = Vector512.LoadUnsafe(ref dstUintRef, (nuint)i);
                Vector512<uint> packed = rOut.AsUInt32() | (gOut.AsUInt32() << 8) | (bOut.AsUInt32() << 16) | (orig & alphaMask);
                packed.StoreUnsafe(ref dstUintRef, (nuint)i);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && count - i >= 8)
        {
            var one = Vector256<float>.One;
            var half = Vector256.Create(0.5f);
            var zero = Vector256<float>.Zero;
            var max255 = Vector256.Create(255.0f);
            var alphaMask = Vector256.Create(0xFF000000u);
            var rangeScale = Vector256.Create(negRangeLog2Scale);
            bool hasFma = Fma.IsSupported;
            int simdEnd = count - 8;

            for (; i <= simdEnd; i += 8)
            {
                int centerCol = xStart + i + radius;
                int centerOff = centerRowOffset + centerCol;

                Vector256<int> rP = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref rBase, centerOff))).AsByte());
                Vector256<int> gP = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref gBase, centerOff))).AsByte());
                Vector256<int> bP = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref bBase, centerOff))).AsByte());

                Vector256<float> sumR = Vector256.ConvertToSingle(rP);
                Vector256<float> sumG = Vector256.ConvertToSingle(gP);
                Vector256<float> sumB = Vector256.ConvertToSingle(bP);
                Vector256<float> sumW = one;

                int planeColBase = xStart + i;

                for (int ky = 0; ky < radius; ky++)
                {
                    int qRowBase = Unsafe.Add(ref offRef, ky) + planeColBase;
                    int swRowBase = ky * kernelSize;
                    for (int kx = 0; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx2(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector256.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            hasFma,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                {
                    int qRowBase = Unsafe.Add(ref offRef, radius) + planeColBase;
                    int swRowBase = radius * kernelSize;
                    for (int kx = 0; kx < radius; kx++)
                    {
                        AccumulateTapAvx2(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector256.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            hasFma,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                    for (int kx = radius + 1; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx2(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector256.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            hasFma,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                for (int ky = radius + 1; ky < kernelSize; ky++)
                {
                    int qRowBase = Unsafe.Add(ref offRef, ky) + planeColBase;
                    int swRowBase = ky * kernelSize;
                    for (int kx = 0; kx < kernelSize; kx++)
                    {
                        AccumulateTapAvx2(
                            ref rBase, ref gBase, ref bBase,
                            qRowBase + kx,
                            rP, gP, bP,
                            Vector256.Create(Unsafe.Add(ref sLog2Ref, swRowBase + kx)),
                            rangeScale,
                            hasFma,
                            ref sumR, ref sumG, ref sumB, ref sumW);
                    }
                }

                Vector256<float> invW = one / sumW;
                Vector256<float> scaledR = hasFma ? Fma.MultiplyAdd(sumR, invW, half) : sumR * invW + half;
                Vector256<float> scaledG = hasFma ? Fma.MultiplyAdd(sumG, invW, half) : sumG * invW + half;
                Vector256<float> scaledB = hasFma ? Fma.MultiplyAdd(sumB, invW, half) : sumB * invW + half;

                Vector256<int> rOut = Avx.ConvertToVector256Int32WithTruncation(Vector256.Min(Vector256.Max(scaledR, zero), max255));
                Vector256<int> gOut = Avx.ConvertToVector256Int32WithTruncation(Vector256.Min(Vector256.Max(scaledG, zero), max255));
                Vector256<int> bOut = Avx.ConvertToVector256Int32WithTruncation(Vector256.Min(Vector256.Max(scaledB, zero), max255));

                Vector256<uint> orig = Vector256.LoadUnsafe(ref dstUintRef, (nuint)i);
                Vector256<uint> packed = rOut.AsUInt32() | (gOut.AsUInt32() << 8) | (bOut.AsUInt32() << 16) | (orig & alphaMask);
                packed.StoreUnsafe(ref dstUintRef, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            int centerCol = xStart + i + radius;
            int centerOff = centerRowOffset + centerCol;

            int rP = Unsafe.Add(ref rBase, centerOff);
            int gP = Unsafe.Add(ref gBase, centerOff);
            int bP = Unsafe.Add(ref bBase, centerOff);

            float sumR = rP;
            float sumG = gP;
            float sumB = bP;
            float sumW = 1.0f;

            int planeColBase = xStart + i;
            for (int ky = 0; ky < kernelSize; ky++)
            {
                int qRowBase = Unsafe.Add(ref offRef, ky) + planeColBase;
                int swRowBase = ky * kernelSize;

                for (int kx = 0; kx < kernelSize; kx++)
                {
                    if (ky == radius && kx == radius)
                        continue;

                    int qOff = qRowBase + kx;
                    int rQ = Unsafe.Add(ref rBase, qOff);
                    int gQ = Unsafe.Add(ref gBase, qOff);
                    int bQ = Unsafe.Add(ref bBase, qOff);

                    int dist = Math.Abs(rQ - rP) + Math.Abs(gQ - gP) + Math.Abs(bQ - bP);
                    float w = Unsafe.Add(ref swRef, swRowBase + kx) * Unsafe.Add(ref lutRef, dist);

                    sumW += w;
                    sumR += w * rQ;
                    sumG += w * gQ;
                    sumB += w * bQ;
                }
            }

            float invW = 1.0f / sumW;
            byte rOut = (byte)Math.Clamp((int)(sumR * invW + 0.5f), 0, 255);
            byte gOut = (byte)Math.Clamp((int)(sumG * invW + 0.5f), 0, 255);
            byte bOut = (byte)Math.Clamp((int)(sumB * invW + 0.5f), 0, 255);

            PixelData orig = dstPixels[i];
            dstPixels[i] = new PixelData(rOut, gOut, bOut, orig.A);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AccumulateTapAvx512(
        ref byte rBase,
        ref byte gBase,
        ref byte bBase,
        int qOff,
        Vector512<int> rP,
        Vector512<int> gP,
        Vector512<int> bP,
        Vector512<float> spatialLog2,
        Vector512<float> negRangeLog2Scale,
        ref Vector512<float> sumR,
        ref Vector512<float> sumG,
        ref Vector512<float> sumB,
        ref Vector512<float> sumW)
    {
        Vector512<int> rQ = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref rBase, (nuint)qOff));
        Vector512<int> gQ = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref gBase, (nuint)qOff));
        Vector512<int> bQ = Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref bBase, (nuint)qOff));

        Vector512<int> dist = Vector512.Abs(rQ - rP) + Vector512.Abs(gQ - gP) + Vector512.Abs(bQ - bP);
        Vector512<float> distF = Vector512.ConvertToSingle(dist);
        Vector512<float> t = Avx512F.FusedMultiplyAdd(distF * distF, negRangeLog2Scale, spatialLog2);
        Vector512<float> w = FastExp2Avx512(t);

        sumW += w;
        sumR = Avx512F.FusedMultiplyAdd(w, Vector512.ConvertToSingle(rQ), sumR);
        sumG = Avx512F.FusedMultiplyAdd(w, Vector512.ConvertToSingle(gQ), sumG);
        sumB = Avx512F.FusedMultiplyAdd(w, Vector512.ConvertToSingle(bQ), sumB);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AccumulateTapAvx2(
        ref byte rBase,
        ref byte gBase,
        ref byte bBase,
        int qOff,
        Vector256<int> rP,
        Vector256<int> gP,
        Vector256<int> bP,
        Vector256<float> spatialLog2,
        Vector256<float> negRangeLog2Scale,
        bool hasFma,
        ref Vector256<float> sumR,
        ref Vector256<float> sumG,
        ref Vector256<float> sumB,
        ref Vector256<float> sumW)
    {
        Vector256<int> rQ = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref rBase, qOff))).AsByte());
        Vector256<int> gQ = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref gBase, qOff))).AsByte());
        Vector256<int> bQ = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref bBase, qOff))).AsByte());

        Vector256<int> dist = Vector256.Abs(rQ - rP) + Vector256.Abs(gQ - gP) + Vector256.Abs(bQ - bP);
        Vector256<float> distF = Vector256.ConvertToSingle(dist);
        Vector256<float> distSq = distF * distF;
        Vector256<float> t = hasFma
            ? Fma.MultiplyAdd(distSq, negRangeLog2Scale, spatialLog2)
            : distSq * negRangeLog2Scale + spatialLog2;
        Vector256<float> w = FastExp2Avx2(t, hasFma);

        Vector256<float> rf = Vector256.ConvertToSingle(rQ);
        Vector256<float> gf = Vector256.ConvertToSingle(gQ);
        Vector256<float> bf = Vector256.ConvertToSingle(bQ);

        sumW += w;
        if (hasFma)
        {
            sumR = Fma.MultiplyAdd(w, rf, sumR);
            sumG = Fma.MultiplyAdd(w, gf, sumG);
            sumB = Fma.MultiplyAdd(w, bf, sumB);
        }
        else
        {
            sumR += w * rf;
            sumG += w * gf;
            sumB += w * bf;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<float> FastExp2Avx512(Vector512<float> t)
    {
        t = Vector512.Max(t, Vector512.Create(-126.0f));
        Vector512<int> k = Avx512F.ConvertToVector512Int32(t);
        Vector512<float> f = t - Vector512.ConvertToSingle(k);

        Vector512<float> p = Avx512F.FusedMultiplyAdd(f, Vector512.Create(0.0013333558f), Vector512.Create(0.0096181291f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(0.0555041087f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(0.2402265070f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(0.6931471806f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512<float>.One);

        Vector512<float> pow2k = ((k + Vector512.Create(127)) << 23).AsSingle();
        return p * pow2k;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> FastExp2Avx2(Vector256<float> t, bool hasFma)
    {
        t = Vector256.Max(t, Vector256.Create(-126.0f));
        Vector256<int> k = Avx.ConvertToVector256Int32(t);
        Vector256<float> f = t - Vector256.ConvertToSingle(k);

        Vector256<float> p;
        if (hasFma)
        {
            p = Fma.MultiplyAdd(f, Vector256.Create(0.0013333558f), Vector256.Create(0.0096181291f));
            p = Fma.MultiplyAdd(f, p, Vector256.Create(0.0555041087f));
            p = Fma.MultiplyAdd(f, p, Vector256.Create(0.2402265070f));
            p = Fma.MultiplyAdd(f, p, Vector256.Create(0.6931471806f));
            p = Fma.MultiplyAdd(f, p, Vector256<float>.One);
        }
        else
        {
            p = f * Vector256.Create(0.0013333558f) + Vector256.Create(0.0096181291f);
            p = f * p + Vector256.Create(0.0555041087f);
            p = f * p + Vector256.Create(0.2402265070f);
            p = f * p + Vector256.Create(0.6931471806f);
            p = f * p + Vector256<float>.One;
        }

        Vector256<float> pow2k = ((k + Vector256.Create(127)) << 23).AsSingle();
        return p * pow2k;
    }
}
