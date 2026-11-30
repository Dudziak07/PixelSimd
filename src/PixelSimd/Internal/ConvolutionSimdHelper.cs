using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PixelSimd.Internal;

internal static class ConvolutionSimdHelper
{
    private const int ParallelRowWorkThreshold = 65_536;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static BorderMode ValidateBorderMode(
        BorderMode mode,
        [CallerArgumentExpression(nameof(mode))] string? paramName = null)
    {
        if (mode is not (BorderMode.Clamp or BorderMode.Reflect or BorderMode.Preserve))
            throw new ArgumentOutOfRangeException(paramName, mode, "Unsupported border mode.");
        return mode;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int MapCoordinate(int coord, int length, BorderMode borderMode)
    {
        if ((uint)coord < (uint)length)
            return coord;

        if (borderMode == BorderMode.Clamp || length <= 1)
            return coord < 0 ? 0 : length - 1;

        int period = 2 * (length - 1);
        int m = coord % period;
        if (m < 0)
            m += period;
        return m >= length ? period - m : m;
    }

    internal static (int BandCount, PixelData[][]? Seams, PixelData[]? BottomTail, int TailStartRow) PrepareBands(
        PixelData[] pixels,
        int width,
        int height,
        int radius,
        BorderMode borderMode,
        out int interiorStart,
        out int interiorRows,
        out int rowsPerBand,
        out int remainderRows)
    {
        if (borderMode == BorderMode.Preserve)
        {
            interiorStart = radius;
            interiorRows = height - 2 * radius;
            if (interiorRows <= 0 || width <= 2 * radius)
            {
                rowsPerBand = 0;
                remainderRows = 0;
                return (0, null, null, height);
            }
        }
        else
        {
            interiorStart = 0;
            interiorRows = height;
            if (interiorRows <= 0 || width <= 0)
            {
                rowsPerBand = 0;
                remainderRows = 0;
                return (0, null, null, height);
            }
        }

        int bandCount;
        if (interiorRows * width < ParallelRowWorkThreshold || Environment.ProcessorCount <= 1 || interiorRows < Math.Max(2, radius) * 2)
        {
            bandCount = 1;
        }
        else
        {
            int maxBands = interiorRows / Math.Max(radius, 8);
            bandCount = Math.Clamp(maxBands, 1, Environment.ProcessorCount);
        }

        rowsPerBand = interiorRows / bandCount;
        remainderRows = interiorRows % bandCount;

        PixelData[][]? seams = null;
        PixelData[]? bottomTail = null;
        int tailStartRow = height;

        try
        {
            if (bandCount > 1)
            {
                seams = new PixelData[bandCount - 1][];
                int seamRows = 2 * radius;
                int seamElements = seamRows * width;
                int cursor = interiorStart;

                for (int b = 0; b < bandCount - 1; b++)
                {
                    int bandRows = rowsPerBand + (b < remainderRows ? 1 : 0);
                    int seamY = cursor + bandRows;
                    cursor = seamY;

                    var rented = ArrayPool<PixelData>.Shared.Rent(seamElements);
                    pixels.AsSpan((seamY - radius) * width, seamElements).CopyTo(rented.AsSpan(0, seamElements));
                    seams[b] = rented;
                }
            }

            if (borderMode == BorderMode.Reflect)
            {
                int tailCount = Math.Min(radius + 1, height);
                tailStartRow = height - tailCount;
                int tailElements = tailCount * width;
                bottomTail = ArrayPool<PixelData>.Shared.Rent(tailElements);
                pixels.AsSpan(tailStartRow * width, tailElements).CopyTo(bottomTail.AsSpan(0, tailElements));
            }
        }
        catch
        {
            ReturnBands(seams, bottomTail);
            throw;
        }

        return (bandCount, seams, bottomTail, tailStartRow);
    }

    internal static void ReturnBands(PixelData[][]? seams, PixelData[]? bottomTail)
    {
        if (seams != null)
        {
            for (int i = 0; i < seams.Length; i++)
            {
                if (seams[i] != null)
                    ArrayPool<PixelData>.Shared.Return(seams[i]);
            }
        }

        if (bottomTail != null)
            ArrayPool<PixelData>.Shared.Return(bottomTail);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GetBandBounds(int bandIndex, int interiorStart, int rowsPerBand, int remainderRows, out int y0, out int y1)
    {
        int offset = bandIndex * rowsPerBand + Math.Min(bandIndex, remainderRows);
        int count = rowsPerBand + (bandIndex < remainderRows ? 1 : 0);
        y0 = interiorStart + offset;
        y1 = y0 + count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ReadOnlySpan<PixelData> GetSourceRow(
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
        out int resolvedY)
    {
        resolvedY = MapCoordinate(srcY, height, borderMode);

        if (seams != null)
        {
            if (bandIndex > 0 && resolvedY < y0)
                return seams[bandIndex - 1].AsSpan((resolvedY - (y0 - radius)) * width, width);

            if (bandIndex < bandCount - 1 && resolvedY >= y1)
                return seams[bandIndex].AsSpan((radius + (resolvedY - y1)) * width, width);
        }

        if (bottomTail != null && resolvedY >= tailStartRow)
            return bottomTail.AsSpan((resolvedY - tailStartRow) * width, width);

        return pixels.AsSpan(resolvedY * width, width);
    }

    public static void ApplyBoxBlur3x3(ImageBuffer imageBuffer, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ValidateBorderMode(borderMode);
        Apply3x3NeighborhoodFilter(imageBuffer, isEdgeDetection: false, borderMode);
    }

    public static void ApplyEdgeDetection3x3(ImageBuffer imageBuffer, BorderMode borderMode = BorderMode.Reflect)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ValidateBorderMode(borderMode);
        Apply3x3NeighborhoodFilter(imageBuffer, isEdgeDetection: true, borderMode);
    }

    private static void Apply3x3NeighborhoodFilter(ImageBuffer imageBuffer, bool isEdgeDetection, BorderMode borderMode)
    {
        int width = imageBuffer.Width;
        int height = imageBuffer.Height;
        var pixels = imageBuffer.Pixels;
        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < 3 || height < 3))
            return;

        var (bandCount, seams, bottomTail, tailStartRow) = PrepareBands(pixels, width, height, 1, borderMode,
            out int interiorStart, out int interiorRows, out int rowsPerBand, out int remainderRows);
        if (bandCount == 0)
            return;

        try
        {
            if (bandCount == 1)
            {
                Process3x3Band(pixels, null, bottomTail, tailStartRow, width, height, borderMode, bandIndex: 0, bandCount: 1, interiorStart, interiorStart + interiorRows, isEdgeDetection);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    Process3x3Band(pixels, seams, bottomTail, tailStartRow, width, height, borderMode, bandIndex, bandCount, y0, y1, isEdgeDetection);
                });
            }
        }
        finally
        {
            ReturnBands(seams, bottomTail);
        }
    }

    public static void ApplySeparableGaussianBlur(ImageBuffer imageBuffer, float[] kernel1D, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ArgumentNullException.ThrowIfNull(kernel1D);
        ValidateBorderMode(borderMode);

        int width = imageBuffer.Width;
        int height = imageBuffer.Height;
        int kernelSize = kernel1D.Length;
        int radius = kernelSize / 2;
        var pixels = imageBuffer.Pixels;

        if (width <= 0 || height <= 0 || pixels.Length < width * height || radius == 0 || (kernelSize & 1) == 0)
            return;
        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return;

        var (bandCount, seams, bottomTail, tailStartRow) = PrepareBands(pixels, width, height, radius, borderMode,
            out int interiorStart, out int interiorRows, out int rowsPerBand, out int remainderRows);
        if (bandCount == 0)
            return;

        try
        {
            if (bandCount == 1)
            {
                ProcessGaussianBand(pixels, null, bottomTail, tailStartRow, width, height, kernelSize, radius, kernel1D, borderMode, 0, 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessGaussianBand(pixels, seams, bottomTail, tailStartRow, width, height, kernelSize, radius, kernel1D, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ReturnBands(seams, bottomTail);
        }
    }

    public static void ApplySeparableGaussianBlur(ImageBuffer imageBuffer, ReadOnlySpan<float> kernel1D, BorderMode borderMode = BorderMode.Clamp) =>
        ApplySeparableGaussianBlur(imageBuffer, kernel1D.ToArray(), borderMode);

    public static void ApplyUnsharpMask(ImageBuffer imageBuffer, float[] kernel1D, float amount, int threshold, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ArgumentNullException.ThrowIfNull(kernel1D);
        ValidateBorderMode(borderMode);

        if (amount == 0.0f)
            return;

        int width = imageBuffer.Width;
        int height = imageBuffer.Height;
        int kernelSize = kernel1D.Length;
        int radius = kernelSize / 2;
        var pixels = imageBuffer.Pixels;

        if (width <= 0 || height <= 0 || pixels.Length < width * height || radius == 0 || (kernelSize & 1) == 0)
            return;
        if (borderMode == BorderMode.Preserve && (width < kernelSize || height < kernelSize))
            return;

        var (bandCount, seams, bottomTail, tailStartRow) = PrepareBands(pixels, width, height, radius, borderMode,
            out int interiorStart, out int interiorRows, out int rowsPerBand, out int remainderRows);
        if (bandCount == 0)
            return;

        try
        {
            if (bandCount == 1)
            {
                ProcessUnsharpBand(pixels, null, bottomTail, tailStartRow, width, height, kernelSize, radius, kernel1D, amount, threshold, borderMode, 0, 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessUnsharpBand(pixels, seams, bottomTail, tailStartRow, width, height, kernelSize, radius, kernel1D, amount, threshold, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ReturnBands(seams, bottomTail);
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
        int y1,
        bool isEdgeDetection)
    {
        bool includeBorders = borderMode != BorderMode.Preserve;
        int rowUshorts = width * 4;
        ushort[] ring = ArrayPool<ushort>.Shared.Rent(rowUshorts * 3);
        try
        {
            var h0 = ring.AsSpan(0, rowUshorts);
            var h1 = ring.AsSpan(rowUshorts, rowUshorts);
            var h2 = ring.AsSpan(rowUshorts * 2, rowUshorts);

            ComputeHorizontalSum3(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0 - 1, out _), h0, width, borderMode);
            ComputeHorizontalSum3(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0, out _), h1, width, borderMode);

            for (int y = y0; y < y1; y++)
            {
                ComputeHorizontalSum3(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y + 1, out _), h2, width, borderMode);
                var dstRow = pixels.AsSpan(y * width, width);

                if (isEdgeDetection)
                    CombineEdgeRow(h0, h1, h2, dstRow, width, includeBorders);
                else
                    CombineBoxBlurRow(h0, h1, h2, dstRow, width, includeBorders);

                var tmp = h0;
                h0 = h1;
                h1 = h2;
                h2 = tmp;
            }
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(ring);
        }
    }

    private static void ComputeHorizontalSum3(ReadOnlySpan<PixelData> srcRow, Span<ushort> dstUshorts, int width, BorderMode borderMode)
    {
        ReadOnlySpan<byte> srcBytes = MemoryMarshal.AsBytes(srcRow);
        ref byte srcRef = ref MemoryMarshal.GetReference(srcBytes);
        ref ushort dstRef = ref MemoryMarshal.GetReference(dstUshorts);

        if (borderMode != BorderMode.Preserve)
        {
            WriteHorizontalSum3BorderPixel(ref srcRef, ref dstRef, 0, width, borderMode);
            if (width > 1)
                WriteHorizontalSum3BorderPixel(ref srcRef, ref dstRef, width - 1, width, borderMode);
        }

        int x = 1;
        int end = width - 1;

        if (Avx512BW.IsSupported && end - x >= 8)
        {
            int simdEnd = end - 8;
            for (; x <= simdEnd; x += 8)
            {
                int bOff = (x - 1) * 4;
                Vector512<ushort> left = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref srcRef, (nuint)bOff)).AsUInt16();
                Vector512<ushort> mid = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref srcRef, (nuint)(bOff + 4))).AsUInt16();
                Vector512<ushort> right = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref srcRef, (nuint)(bOff + 8))).AsUInt16();
                (left + mid + right).StoreUnsafe(ref dstRef, (nuint)(x * 4));
            }
        }

        if (Avx2.IsSupported && end - x >= 4)
        {
            int simdEnd = end - 4;
            for (; x <= simdEnd; x += 4)
            {
                int bOff = (x - 1) * 4;
                Vector256<ushort> left = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref srcRef, (nuint)bOff)).AsUInt16();
                Vector256<ushort> mid = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref srcRef, (nuint)(bOff + 4))).AsUInt16();
                Vector256<ushort> right = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref srcRef, (nuint)(bOff + 8))).AsUInt16();
                (left + mid + right).StoreUnsafe(ref dstRef, (nuint)(x * 4));
            }
        }

        for (; x < end; x++)
        {
            int u = x * 4;
            int b = (x - 1) * 4;
            Unsafe.Add(ref dstRef, u) = (ushort)(Unsafe.Add(ref srcRef, b) + Unsafe.Add(ref srcRef, b + 4) + Unsafe.Add(ref srcRef, b + 8));
            Unsafe.Add(ref dstRef, u + 1) = (ushort)(Unsafe.Add(ref srcRef, b + 1) + Unsafe.Add(ref srcRef, b + 5) + Unsafe.Add(ref srcRef, b + 9));
            Unsafe.Add(ref dstRef, u + 2) = (ushort)(Unsafe.Add(ref srcRef, b + 2) + Unsafe.Add(ref srcRef, b + 6) + Unsafe.Add(ref srcRef, b + 10));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteHorizontalSum3BorderPixel(
        ref byte srcRef,
        ref ushort dstRef,
        int x,
        int width,
        BorderMode borderMode)
    {
        int bl = MapCoordinate(x - 1, width, borderMode) * 4;
        int bm = x * 4;
        int br = MapCoordinate(x + 1, width, borderMode) * 4;
        int u = x * 4;
        Unsafe.Add(ref dstRef, u) = (ushort)(Unsafe.Add(ref srcRef, bl) + Unsafe.Add(ref srcRef, bm) + Unsafe.Add(ref srcRef, br));
        Unsafe.Add(ref dstRef, u + 1) = (ushort)(Unsafe.Add(ref srcRef, bl + 1) + Unsafe.Add(ref srcRef, bm + 1) + Unsafe.Add(ref srcRef, br + 1));
        Unsafe.Add(ref dstRef, u + 2) = (ushort)(Unsafe.Add(ref srcRef, bl + 2) + Unsafe.Add(ref srcRef, bm + 2) + Unsafe.Add(ref srcRef, br + 2));
    }

    private static void CombineBoxBlurRow(
        ReadOnlySpan<ushort> h0,
        ReadOnlySpan<ushort> h1,
        ReadOnlySpan<ushort> h2,
        Span<PixelData> rowPixels,
        int width,
        bool includeBorders)
    {
        ref ushort r0 = ref MemoryMarshal.GetReference(h0);
        ref ushort r1 = ref MemoryMarshal.GetReference(h1);
        ref ushort r2 = ref MemoryMarshal.GetReference(h2);
        Span<byte> dstBytes = MemoryMarshal.AsBytes(rowPixels);
        ref byte dstRef = ref MemoryMarshal.GetReference(dstBytes);

        int x = includeBorders ? 0 : 1;
        int end = includeBorders ? width : width - 1;

        if (Avx512BW.IsSupported && BitConverter.IsLittleEndian && end - x >= 8)
        {
            var inv9 = Vector512.Create((ushort)7282); // (sum * 7282) >> 16 matches sum / 9 for [0..2295]
            var rgbMask = Vector256.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector256.Create(0xFF000000u).AsByte();
            int simdEnd = end - 8;

            for (; x <= simdEnd; x += 8)
            {
                int offset = x * 4; // 4 ushorts and 4 bytes per RGBA pixel
                Vector512<ushort> sum = Vector512.LoadUnsafe(ref r0, (nuint)offset)
                                      + Vector512.LoadUnsafe(ref r1, (nuint)offset)
                                      + Vector512.LoadUnsafe(ref r2, (nuint)offset);
                Vector512<ushort> avg = Avx512BW.MultiplyHigh(sum, inv9);
                Vector256<byte> packed = Vector512.Narrow(avg, avg).GetLower();
                Vector256<byte> orig = Vector256.LoadUnsafe(ref dstRef, (nuint)offset);
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 4)
        {
            var inv9 = Vector256.Create((ushort)7282);
            var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector128.Create(0xFF000000u).AsByte();
            int simdEnd = end - 4;

            for (; x <= simdEnd; x += 4)
            {
                int offset = x * 4;
                Vector256<ushort> sum = Vector256.LoadUnsafe(ref r0, (nuint)offset)
                                      + Vector256.LoadUnsafe(ref r1, (nuint)offset)
                                      + Vector256.LoadUnsafe(ref r2, (nuint)offset);
                Vector256<ushort> avg = Avx2.MultiplyHigh(sum, inv9);
                Vector128<byte> packed = Vector256.Narrow(avg, avg).GetLower();
                Vector128<byte> orig = Vector128.LoadUnsafe(ref dstRef, (nuint)offset);
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        for (; x < end; x++)
        {
            int u = x * 4;
            byte rr = (byte)(((Unsafe.Add(ref r0, u) + Unsafe.Add(ref r1, u) + Unsafe.Add(ref r2, u)) * 7282u) >> 16);
            byte gg = (byte)(((Unsafe.Add(ref r0, u + 1) + Unsafe.Add(ref r1, u + 1) + Unsafe.Add(ref r2, u + 1)) * 7282u) >> 16);
            byte bb = (byte)(((Unsafe.Add(ref r0, u + 2) + Unsafe.Add(ref r1, u + 2) + Unsafe.Add(ref r2, u + 2)) * 7282u) >> 16);
            Unsafe.Add(ref dstRef, u) = rr;
            Unsafe.Add(ref dstRef, u + 1) = gg;
            Unsafe.Add(ref dstRef, u + 2) = bb;
        }
    }

    private static void CombineEdgeRow(
        ReadOnlySpan<ushort> h0,
        ReadOnlySpan<ushort> h1,
        ReadOnlySpan<ushort> h2,
        Span<PixelData> rowPixels,
        int width,
        bool includeBorders)
    {
        ref ushort r0 = ref MemoryMarshal.GetReference(h0);
        ref ushort r1 = ref MemoryMarshal.GetReference(h1);
        ref ushort r2 = ref MemoryMarshal.GetReference(h2);
        Span<byte> dstBytes = MemoryMarshal.AsBytes(rowPixels);
        ref byte dstRef = ref MemoryMarshal.GetReference(dstBytes);

        int x = includeBorders ? 0 : 1;
        int end = includeBorders ? width : width - 1;

        if (Avx512BW.IsSupported && BitConverter.IsLittleEndian && end - x >= 8)
        {
            var nine = Vector512.Create((ushort)9);
            var max255 = Vector512.Create((ushort)255);
            var rgbMask = Vector256.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector256.Create(0xFF000000u).AsByte();
            int simdEnd = end - 8;

            for (; x <= simdEnd; x += 8)
            {
                int offset = x * 4;
                Vector256<byte> orig = Vector256.LoadUnsafe(ref dstRef, (nuint)offset);
                Vector512<ushort> boxSum = Vector512.LoadUnsafe(ref r0, (nuint)offset)
                                         + Vector512.LoadUnsafe(ref r1, (nuint)offset)
                                         + Vector512.LoadUnsafe(ref r2, (nuint)offset);
                Vector512<ushort> center9 = Avx512BW.ConvertToVector512Int16(orig).AsUInt16() * nine;
                Vector512<ushort> diff = Vector512.Min(Vector512.Max(center9, boxSum) - Vector512.Min(center9, boxSum), max255);
                Vector256<byte> packed = Vector512.Narrow(diff, diff).GetLower();
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 4)
        {
            var nine = Vector256.Create((ushort)9);
            var max255 = Vector256.Create((ushort)255);
            var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector128.Create(0xFF000000u).AsByte();
            int simdEnd = end - 4;

            for (; x <= simdEnd; x += 4)
            {
                int offset = x * 4;
                Vector128<byte> orig = Vector128.LoadUnsafe(ref dstRef, (nuint)offset);
                Vector256<ushort> boxSum = Vector256.LoadUnsafe(ref r0, (nuint)offset)
                                         + Vector256.LoadUnsafe(ref r1, (nuint)offset)
                                         + Vector256.LoadUnsafe(ref r2, (nuint)offset);
                Vector256<ushort> center9 = Avx2.ConvertToVector256Int16(orig).AsUInt16() * nine;
                Vector256<ushort> diff = Vector256.Min(Vector256.Max(center9, boxSum) - Vector256.Min(center9, boxSum), max255);
                Vector128<byte> packed = Vector256.Narrow(diff, diff).GetLower();
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        for (; x < end; x++)
        {
            int u = x * 4;
            int dr = Math.Abs(9 * Unsafe.Add(ref dstRef, u) - (Unsafe.Add(ref r0, u) + Unsafe.Add(ref r1, u) + Unsafe.Add(ref r2, u)));
            int dg = Math.Abs(9 * Unsafe.Add(ref dstRef, u + 1) - (Unsafe.Add(ref r0, u + 1) + Unsafe.Add(ref r1, u + 1) + Unsafe.Add(ref r2, u + 1)));
            int db = Math.Abs(9 * Unsafe.Add(ref dstRef, u + 2) - (Unsafe.Add(ref r0, u + 2) + Unsafe.Add(ref r1, u + 2) + Unsafe.Add(ref r2, u + 2)));
            Unsafe.Add(ref dstRef, u) = (byte)Math.Min(255, dr);
            Unsafe.Add(ref dstRef, u + 1) = (byte)Math.Min(255, dg);
            Unsafe.Add(ref dstRef, u + 2) = (byte)Math.Min(255, db);
        }
    }

    private static void ProcessGaussianBand(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int kernelSize,
        int radius,
        float[] kernel1D,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        const int MaxStripWidth = 1024;
        bool includeBorders = borderMode != BorderMode.Preserve;
        int rowFloats = width * 4;

        if (kernelSize * rowFloats <= 65_536)
        {
            // Pad stride by 16 floats (64 bytes) when a row is a multiple of 1 KB to avoid L1D 4K-aliasing.
            int rowStride = (rowFloats & 255) == 0 ? rowFloats + 16 : rowFloats;
            float[] ring = ArrayPool<float>.Shared.Rent(kernelSize * rowStride);
            try
            {
                for (int i = 0; i < kernelSize - 1; i++)
                {
                    int srcY = y0 - radius + i;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out _);
                    HorizontalGaussianRow(srcRow, ring.AsSpan(i * rowStride, rowFloats), width, radius, kernel1D, borderMode);
                }

                int nextSlot = kernelSize - 1;
                int centerSlot = radius;
                int outXStart = includeBorders ? 0 : radius;
                int outCount = includeBorders ? width : width - 2 * radius;

                for (int y = y0; y < y1; y++)
                {
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, y + radius, out _);
                    HorizontalGaussianRow(srcRow, ring.AsSpan(nextSlot * rowStride, rowFloats), width, radius, kernel1D, borderMode);

                    VerticalGaussianRow(
                        ring,
                        rowStride,
                        kernelSize,
                        centerSlot,
                        radius,
                        kernel1D,
                        pixels.AsSpan(y * width + outXStart, outCount),
                        outXStart,
                        outCount);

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
                ArrayPool<float>.Shared.Return(ring);
            }

            return;
        }

        int stripWidth = Math.Clamp(65_536 / (kernelSize * 4), Math.Max(64, radius), MaxStripWidth);
        int maxTempLen = stripWidth + 2 * radius;
        int maxRowFloats = maxTempLen * 4;
        int maxRowStride = maxRowFloats + 16;
        int bandRows = y1 - y0;
        int xLoopStart = includeBorders ? 0 : radius;
        int xLoopEnd = includeBorders ? width : width - radius;
        bool needsHalos = (xLoopEnd - xLoopStart) > stripWidth;
        int haloLen = needsHalos ? bandRows * radius : 0;

        float[]? tiledRing = null;
        PixelData[]? tempRowArr = null;
        PixelData[]? curLeftHaloArr = null;
        PixelData[]? nextLeftHaloArr = null;
        try
        {
            tiledRing = ArrayPool<float>.Shared.Rent(kernelSize * maxRowStride);
            tempRowArr = ArrayPool<PixelData>.Shared.Rent(maxTempLen);
            if (needsHalos)
            {
                curLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
                nextLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
            }
            for (int xStart = xLoopStart; xStart < xLoopEnd; xStart += stripWidth)
            {
                int xEnd = Math.Min(xStart + stripWidth, xLoopEnd);
                int stripLen = xEnd - xStart;
                int tempLen = stripLen + 2 * radius;
                int stripRowFloats = tempLen * 4;
                int stripRowStride = (stripRowFloats & 255) == 0 ? stripRowFloats + 16 : stripRowFloats;
                bool hasLeftHalo = xStart > xLoopStart;
                bool hasNextStrip = xEnd < xLoopEnd;

                Span<PixelData> tempRow = tempRowArr.AsSpan(0, tempLen);
                Span<PixelData> curLeftHalo = curLeftHaloArr is not null ? curLeftHaloArr.AsSpan(0, haloLen) : default;
                Span<PixelData> nextLeftHalo = nextLeftHaloArr is not null ? nextLeftHaloArr.AsSpan(0, haloLen) : default;

                for (int i = 0; i < kernelSize - 1; i++)
                {
                    int srcY = y0 - radius + i;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out int mappedY);
                    FillStripTempRow(srcRow, mappedY, y0, y1, xStart, stripLen, width, radius, borderMode, hasLeftHalo, curLeftHalo, tempRow);
                    HorizontalGaussianRow(tempRow, tiledRing.AsSpan(i * stripRowStride, stripRowFloats), tempLen, radius, kernel1D, BorderMode.Preserve);
                }

                int nextSlot = kernelSize - 1;
                int centerSlot = radius;

                for (int y = y0; y < y1; y++)
                {
                    int srcY = y + radius;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out int mappedY);
                    FillStripTempRow(srcRow, mappedY, y0, y1, xStart, stripLen, width, radius, borderMode, hasLeftHalo, curLeftHalo, tempRow);
                    HorizontalGaussianRow(tempRow, tiledRing.AsSpan(nextSlot * stripRowStride, stripRowFloats), tempLen, radius, kernel1D, BorderMode.Preserve);

                    if (hasNextStrip)
                    {
                        pixels.AsSpan(y * width + xEnd - radius, radius)
                            .CopyTo(nextLeftHalo.Slice((y - y0) * radius, radius));
                    }

                    VerticalGaussianRow(
                        tiledRing,
                        stripRowStride,
                        kernelSize,
                        centerSlot,
                        radius,
                        kernel1D,
                        pixels.AsSpan(y * width + xStart, stripLen),
                        radius,
                        stripLen);

                    nextSlot++;
                    if (nextSlot == kernelSize)
                        nextSlot = 0;

                    centerSlot++;
                    if (centerSlot == kernelSize)
                        centerSlot = 0;
                }

                (curLeftHaloArr, nextLeftHaloArr) = (nextLeftHaloArr, curLeftHaloArr);
            }
        }
        finally
        {
            if (tiledRing is not null)
                ArrayPool<float>.Shared.Return(tiledRing);
            if (tempRowArr is not null)
                ArrayPool<PixelData>.Shared.Return(tempRowArr);
            if (curLeftHaloArr is not null)
                ArrayPool<PixelData>.Shared.Return(curLeftHaloArr);
            if (nextLeftHaloArr is not null)
                ArrayPool<PixelData>.Shared.Return(nextLeftHaloArr);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void FillStripTempRow(
        ReadOnlySpan<PixelData> srcRow,
        int mappedY,
        int y0,
        int y1,
        int xStart,
        int stripLen,
        int width,
        int radius,
        BorderMode borderMode,
        bool hasLeftHalo,
        ReadOnlySpan<PixelData> curLeftHalo,
        Span<PixelData> tempRow)
    {
        if (xStart >= radius)
        {
            if (hasLeftHalo && mappedY >= y0 && mappedY < y1)
                curLeftHalo.Slice((mappedY - y0) * radius, radius).CopyTo(tempRow.Slice(0, radius));
            else
                srcRow.Slice(xStart - radius, radius).CopyTo(tempRow.Slice(0, radius));
        }
        else
        {
            for (int i = 0; i < radius; i++)
                tempRow[i] = srcRow[MapCoordinate(xStart - radius + i, width, borderMode)];
        }

        srcRow.Slice(xStart, stripLen).CopyTo(tempRow.Slice(radius, stripLen));

        int xEnd = xStart + stripLen;
        int availRight = Math.Min(radius, width - xEnd);
        if (availRight > 0)
            srcRow.Slice(xEnd, availRight).CopyTo(tempRow.Slice(radius + stripLen, availRight));

        for (int i = availRight; i < radius; i++)
        {
            int mx = MapCoordinate(xEnd + i, width, borderMode);
            if (hasLeftHalo && mappedY >= y0 && mappedY < y1 && mx >= xStart - radius && mx < xStart)
                tempRow[radius + stripLen + i] = curLeftHalo[(mappedY - y0) * radius + (mx - (xStart - radius))];
            else
                tempRow[radius + stripLen + i] = srcRow[mx];
        }
    }

    private static void HorizontalGaussianRow(
        ReadOnlySpan<PixelData> srcRow,
        Span<float> dstFloats,
        int width,
        int radius,
        float[] kernel1D,
        BorderMode borderMode)
    {
        ReadOnlySpan<byte> srcBytes = MemoryMarshal.AsBytes(srcRow);
        ref byte srcRef = ref MemoryMarshal.GetReference(srcBytes);
        ref float dstRef = ref MemoryMarshal.GetReference(dstFloats);
        ref float kRef = ref MemoryMarshal.GetArrayDataReference(kernel1D);
        float centerWeight = Unsafe.Add(ref kRef, radius);

        if (borderMode != BorderMode.Preserve)
        {
            int leftEnd = Math.Min(radius, width);
            for (int bx = 0; bx < leftEnd; bx++)
                WriteHorizontalGaussianBorderPixel(ref srcRef, ref dstRef, ref kRef, bx, width, radius, centerWeight, borderMode);

            int rightStart = Math.Max(radius, width - radius);
            for (int bx = rightStart; bx < width; bx++)
                WriteHorizontalGaussianBorderPixel(ref srcRef, ref dstRef, ref kRef, bx, width, radius, centerWeight, borderMode);
        }

        int x = radius;
        int end = width - radius;

        if (Avx512F.IsSupported && end - x >= 4)
        {
            var cw = Vector512.Create(centerWeight);
            int simdEnd = end - 4;

            for (; x <= simdEnd; x += 4)
            {
                int centerByteOffset = x * 4;
                Vector512<float> acc = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcRef, (nuint)centerByteOffset))) * cw;

                for (int k = 1; k <= radius; k++)
                {
                    var wk = Vector512.Create(Unsafe.Add(ref kRef, radius + k));
                    int kBytes = k * 4;
                    Vector512<float> left = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcRef, (nuint)(centerByteOffset - kBytes))));
                    Vector512<float> right = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcRef, (nuint)(centerByteOffset + kBytes))));
                    acc = Avx512F.FusedMultiplyAdd(wk, left + right, acc);
                }

                acc.StoreUnsafe(ref dstRef, (nuint)centerByteOffset);
            }
        }

        if (Avx2.IsSupported && end - x >= 2)
        {
            var cw = Vector256.Create(centerWeight);
            bool hasFma = Fma.IsSupported;
            int simdEnd = end - 2;

            for (; x <= simdEnd; x += 2)
            {
                int centerByteOffset = x * 4;
                Vector256<float> acc = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcRef, centerByteOffset))).AsByte())) * cw;

                for (int k = 1; k <= radius; k++)
                {
                    var wk = Vector256.Create(Unsafe.Add(ref kRef, radius + k));
                    int kBytes = k * 4;
                    Vector256<float> left = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcRef, centerByteOffset - kBytes))).AsByte()));
                    Vector256<float> right = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcRef, centerByteOffset + kBytes))).AsByte()));
                    Vector256<float> sum = left + right;
                    acc = hasFma ? Fma.MultiplyAdd(wk, sum, acc) : acc + wk * sum;
                }

                acc.StoreUnsafe(ref dstRef, (nuint)centerByteOffset);
            }
        }

        for (; x < end; x++)
        {
            int b = x * 4;
            float sumR = Unsafe.Add(ref srcRef, b) * centerWeight;
            float sumG = Unsafe.Add(ref srcRef, b + 1) * centerWeight;
            float sumB = Unsafe.Add(ref srcRef, b + 2) * centerWeight;

            for (int k = 1; k <= radius; k++)
            {
                float w = Unsafe.Add(ref kRef, radius + k);
                int lb = (x - k) * 4;
                int rb = (x + k) * 4;
                sumR += (Unsafe.Add(ref srcRef, lb) + Unsafe.Add(ref srcRef, rb)) * w;
                sumG += (Unsafe.Add(ref srcRef, lb + 1) + Unsafe.Add(ref srcRef, rb + 1)) * w;
                sumB += (Unsafe.Add(ref srcRef, lb + 2) + Unsafe.Add(ref srcRef, rb + 2)) * w;
            }

            Unsafe.Add(ref dstRef, b) = sumR;
            Unsafe.Add(ref dstRef, b + 1) = sumG;
            Unsafe.Add(ref dstRef, b + 2) = sumB;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteHorizontalGaussianBorderPixel(
        ref byte srcRef,
        ref float dstRef,
        ref float kRef,
        int x,
        int width,
        int radius,
        float centerWeight,
        BorderMode borderMode)
    {
        int b = x * 4;
        float sumR = Unsafe.Add(ref srcRef, b) * centerWeight;
        float sumG = Unsafe.Add(ref srcRef, b + 1) * centerWeight;
        float sumB = Unsafe.Add(ref srcRef, b + 2) * centerWeight;

        for (int k = 1; k <= radius; k++)
        {
            float w = Unsafe.Add(ref kRef, radius + k);
            int lb = MapCoordinate(x - k, width, borderMode) * 4;
            int rb = MapCoordinate(x + k, width, borderMode) * 4;
            sumR += (Unsafe.Add(ref srcRef, lb) + Unsafe.Add(ref srcRef, rb)) * w;
            sumG += (Unsafe.Add(ref srcRef, lb + 1) + Unsafe.Add(ref srcRef, rb + 1)) * w;
            sumB += (Unsafe.Add(ref srcRef, lb + 2) + Unsafe.Add(ref srcRef, rb + 2)) * w;
        }

        Unsafe.Add(ref dstRef, b) = sumR;
        Unsafe.Add(ref dstRef, b + 1) = sumG;
        Unsafe.Add(ref dstRef, b + 2) = sumB;
    }

    private static void VerticalGaussianRow(
        float[] ring,
        int rowStride,
        int kernelSize,
        int centerSlot,
        int radius,
        float[] kernel1D,
        Span<PixelData> dstPixels,
        int ringXStart,
        int count)
    {
        Span<byte> dstBytes = MemoryMarshal.AsBytes(dstPixels);
        ref byte dstRef = ref MemoryMarshal.GetReference(dstBytes);
        ref float ringBase = ref MemoryMarshal.GetArrayDataReference(ring);
        int centerRowOffset = centerSlot * rowStride;
        float centerWeight = kernel1D[radius];
        int ringBaseX = ringXStart * 4;

        const int MaxStackRadius = 128;
        int[]? rentedOffsets = radius > MaxStackRadius ? ArrayPool<int>.Shared.Rent(radius * 2) : null;
        Span<int> upOffsets = rentedOffsets is not null ? rentedOffsets.AsSpan(0, radius) : stackalloc int[radius];
        Span<int> dnOffsets = rentedOffsets is not null ? rentedOffsets.AsSpan(radius, radius) : stackalloc int[radius];
        try
        {
            for (int k = 1; k <= radius; k++)
            {
                int upSlot = centerSlot - k;
                if (upSlot < 0) upSlot += kernelSize;
                int dnSlot = centerSlot + k;
                if (dnSlot >= kernelSize) dnSlot -= kernelSize;
                upOffsets[k - 1] = upSlot * rowStride;
                dnOffsets[k - 1] = dnSlot * rowStride;
            }

            ref float kRef = ref MemoryMarshal.GetArrayDataReference(kernel1D);
            ref int upRef = ref MemoryMarshal.GetReference(upOffsets);
            ref int dnRef = ref MemoryMarshal.GetReference(dnOffsets);

            int x = 0;
            int end = count;

            if (Avx512F.IsSupported && BitConverter.IsLittleEndian && end - x >= 4)
            {
                var cw = Vector512.Create(centerWeight);
                var minZero = Vector512.Create(0.0f);
                var max255 = Vector512.Create(255.0f);
                var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
                var aMask = Vector128.Create(0xFF000000u).AsByte();
                int simdEnd = end - 4;

                for (; x <= simdEnd; x += 4)
                {
                    int dOff = x * 4;
                    int fOff = ringBaseX + dOff;
                    Vector512<float> acc = Vector512.LoadUnsafe(ref ringBase, (nuint)(centerRowOffset + fOff)) * cw;

                    for (int k = 0; k < radius; k++)
                    {
                        var wk = Vector512.Create(Unsafe.Add(ref kRef, radius + 1 + k));
                        Vector512<float> top = Vector512.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref upRef, k) + fOff));
                        Vector512<float> bot = Vector512.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref dnRef, k) + fOff));
                        acc = Avx512F.FusedMultiplyAdd(wk, top + bot, acc);
                    }

                    acc = Vector512.Min(Vector512.Max(acc, minZero), max255);
                    Vector512<uint> ints = Avx512F.ConvertToVector512Int32WithTruncation(acc).AsUInt32();
                    Vector256<ushort> u16 = Vector512.Narrow(ints, ints).GetLower();
                    Vector128<byte> packed = Vector256.Narrow(u16, u16).GetLower();
                    Vector128<byte> orig = Vector128.LoadUnsafe(ref dstRef, (nuint)dOff);
                    ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)dOff);
                }
            }

            if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 2)
            {
                var cw = Vector256.Create(centerWeight);
                var minZero = Vector256.Create(0.0f);
                var max255 = Vector256.Create(255.0f);
                bool hasFma = Fma.IsSupported;
                int simdEnd = end - 2;

                for (; x <= simdEnd; x += 2)
                {
                    int dOff = x * 4;
                    int fOff = ringBaseX + dOff;
                    Vector256<float> acc = Vector256.LoadUnsafe(ref ringBase, (nuint)(centerRowOffset + fOff)) * cw;

                    for (int k = 0; k < radius; k++)
                    {
                        var wk = Vector256.Create(Unsafe.Add(ref kRef, radius + 1 + k));
                        Vector256<float> top = Vector256.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref upRef, k) + fOff));
                        Vector256<float> bot = Vector256.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref dnRef, k) + fOff));
                        Vector256<float> sum = top + bot;
                        acc = hasFma ? Fma.MultiplyAdd(wk, sum, acc) : acc + wk * sum;
                    }

                    acc = Vector256.Min(Vector256.Max(acc, minZero), max255);
                    Vector256<uint> ints = Avx.ConvertToVector256Int32WithTruncation(acc).AsUInt32();
                    Vector128<ushort> u16 = Vector256.Narrow(ints, ints).GetLower();
                    Vector128<byte> bytes = Vector128.Narrow(u16, u16);

                    ulong packed2Px = bytes.AsUInt64().GetElement(0);
                    ref ulong pxOut2 = ref Unsafe.As<byte, ulong>(ref Unsafe.Add(ref dstRef, dOff));
                    pxOut2 = (packed2Px & 0x00FFFFFF_00FFFFFFul) | (pxOut2 & 0xFF000000_FF000000ul);
                }
            }

            for (; x < end; x++)
            {
                int dOff = x * 4;
                int fOff = ringBaseX + dOff;
                float sumR = Unsafe.Add(ref ringBase, centerRowOffset + fOff) * centerWeight;
                float sumG = Unsafe.Add(ref ringBase, centerRowOffset + fOff + 1) * centerWeight;
                float sumB = Unsafe.Add(ref ringBase, centerRowOffset + fOff + 2) * centerWeight;

                for (int k = 0; k < radius; k++)
                {
                    float w = Unsafe.Add(ref kRef, radius + 1 + k);
                    int uOff = Unsafe.Add(ref upRef, k) + fOff;
                    int dnOff = Unsafe.Add(ref dnRef, k) + fOff;
                    sumR += (Unsafe.Add(ref ringBase, uOff) + Unsafe.Add(ref ringBase, dnOff)) * w;
                    sumG += (Unsafe.Add(ref ringBase, uOff + 1) + Unsafe.Add(ref ringBase, dnOff + 1)) * w;
                    sumB += (Unsafe.Add(ref ringBase, uOff + 2) + Unsafe.Add(ref ringBase, dnOff + 2)) * w;
                }

                Unsafe.Add(ref dstRef, dOff) = (byte)Math.Clamp(sumR, 0.0f, 255.0f);
                Unsafe.Add(ref dstRef, dOff + 1) = (byte)Math.Clamp(sumG, 0.0f, 255.0f);
                Unsafe.Add(ref dstRef, dOff + 2) = (byte)Math.Clamp(sumB, 0.0f, 255.0f);
            }
        }
        finally
        {
            if (rentedOffsets is not null)
                ArrayPool<int>.Shared.Return(rentedOffsets);
        }
    }

    private static void ProcessUnsharpBand(
        PixelData[] pixels,
        PixelData[][]? seams,
        PixelData[]? bottomTail,
        int tailStartRow,
        int width,
        int height,
        int kernelSize,
        int radius,
        float[] kernel1D,
        float amount,
        int threshold,
        BorderMode borderMode,
        int bandIndex,
        int bandCount,
        int y0,
        int y1)
    {
        const int MaxStripWidth = 1024;
        bool includeBorders = borderMode != BorderMode.Preserve;
        int rowFloats = width * 4;

        if (kernelSize * rowFloats <= 65_536)
        {
            int rowStride = (rowFloats & 255) == 0 ? rowFloats + 16 : rowFloats;
            float[] ring = ArrayPool<float>.Shared.Rent(kernelSize * rowStride);
            try
            {
                for (int i = 0; i < kernelSize - 1; i++)
                {
                    int srcY = y0 - radius + i;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out _);
                    HorizontalGaussianRow(srcRow, ring.AsSpan(i * rowStride, rowFloats), width, radius, kernel1D, borderMode);
                }

                int nextSlot = kernelSize - 1;
                int centerSlot = radius;
                int outXStart = includeBorders ? 0 : radius;
                int outCount = includeBorders ? width : width - 2 * radius;

                for (int y = y0; y < y1; y++)
                {
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, y + radius, out _);
                    HorizontalGaussianRow(srcRow, ring.AsSpan(nextSlot * rowStride, rowFloats), width, radius, kernel1D, borderMode);

                    VerticalUnsharpRow(
                        ring,
                        rowStride,
                        kernelSize,
                        centerSlot,
                        radius,
                        kernel1D,
                        amount,
                        threshold,
                        pixels.AsSpan(y * width + outXStart, outCount),
                        outXStart,
                        outCount);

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
                ArrayPool<float>.Shared.Return(ring);
            }

            return;
        }

        int stripWidth = Math.Clamp(65_536 / (kernelSize * 4), Math.Max(64, radius), MaxStripWidth);
        int maxTempLen = stripWidth + 2 * radius;
        int maxRowFloats = maxTempLen * 4;
        int maxRowStride = maxRowFloats + 16;
        int bandRows = y1 - y0;
        int xLoopStart = includeBorders ? 0 : radius;
        int xLoopEnd = includeBorders ? width : width - radius;
        bool needsHalos = (xLoopEnd - xLoopStart) > stripWidth;
        int haloLen = needsHalos ? bandRows * radius : 0;

        float[]? tiledRing = null;
        PixelData[]? tempRowArr = null;
        PixelData[]? curLeftHaloArr = null;
        PixelData[]? nextLeftHaloArr = null;
        try
        {
            tiledRing = ArrayPool<float>.Shared.Rent(kernelSize * maxRowStride);
            tempRowArr = ArrayPool<PixelData>.Shared.Rent(maxTempLen);
            if (needsHalos)
            {
                curLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
                nextLeftHaloArr = ArrayPool<PixelData>.Shared.Rent(haloLen);
            }

            for (int xStart = xLoopStart; xStart < xLoopEnd; xStart += stripWidth)
            {
                int xEnd = Math.Min(xStart + stripWidth, xLoopEnd);
                int stripLen = xEnd - xStart;
                int tempLen = stripLen + 2 * radius;
                int stripRowFloats = tempLen * 4;
                int stripRowStride = (stripRowFloats & 255) == 0 ? stripRowFloats + 16 : stripRowFloats;
                bool hasLeftHalo = xStart > xLoopStart;
                bool hasNextStrip = xEnd < xLoopEnd;

                Span<PixelData> tempRow = tempRowArr.AsSpan(0, tempLen);
                Span<PixelData> curLeftHalo = curLeftHaloArr is not null ? curLeftHaloArr.AsSpan(0, haloLen) : default;
                Span<PixelData> nextLeftHalo = nextLeftHaloArr is not null ? nextLeftHaloArr.AsSpan(0, haloLen) : default;

                for (int i = 0; i < kernelSize - 1; i++)
                {
                    int srcY = y0 - radius + i;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out int mappedY);
                    FillStripTempRow(srcRow, mappedY, y0, y1, xStart, stripLen, width, radius, borderMode, hasLeftHalo, curLeftHalo, tempRow);
                    HorizontalGaussianRow(tempRow, tiledRing.AsSpan(i * stripRowStride, stripRowFloats), tempLen, radius, kernel1D, BorderMode.Preserve);
                }

                int nextSlot = kernelSize - 1;
                int centerSlot = radius;

                for (int y = y0; y < y1; y++)
                {
                    int srcY = y + radius;
                    var srcRow = GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, radius, borderMode, bandIndex, bandCount, y0, y1, srcY, out int mappedY);
                    FillStripTempRow(srcRow, mappedY, y0, y1, xStart, stripLen, width, radius, borderMode, hasLeftHalo, curLeftHalo, tempRow);
                    HorizontalGaussianRow(tempRow, tiledRing.AsSpan(nextSlot * stripRowStride, stripRowFloats), tempLen, radius, kernel1D, BorderMode.Preserve);

                    if (hasNextStrip)
                    {
                        pixels.AsSpan(y * width + xEnd - radius, radius)
                            .CopyTo(nextLeftHalo.Slice((y - y0) * radius, radius));
                    }

                    VerticalUnsharpRow(
                        tiledRing,
                        stripRowStride,
                        kernelSize,
                        centerSlot,
                        radius,
                        kernel1D,
                        amount,
                        threshold,
                        pixels.AsSpan(y * width + xStart, stripLen),
                        radius,
                        stripLen);

                    nextSlot++;
                    if (nextSlot == kernelSize)
                        nextSlot = 0;

                    centerSlot++;
                    if (centerSlot == kernelSize)
                        centerSlot = 0;
                }

                (curLeftHaloArr, nextLeftHaloArr) = (nextLeftHaloArr, curLeftHaloArr);
            }
        }
        finally
        {
            if (tiledRing is not null) ArrayPool<float>.Shared.Return(tiledRing);
            if (tempRowArr is not null) ArrayPool<PixelData>.Shared.Return(tempRowArr);
            if (curLeftHaloArr is not null) ArrayPool<PixelData>.Shared.Return(curLeftHaloArr);
            if (nextLeftHaloArr is not null) ArrayPool<PixelData>.Shared.Return(nextLeftHaloArr);
        }
    }

    private static void VerticalUnsharpRow(
        float[] ring,
        int rowStride,
        int kernelSize,
        int centerSlot,
        int radius,
        float[] kernel1D,
        float amount,
        int threshold,
        Span<PixelData> dstPixels,
        int ringXStart,
        int count)
    {
        const int MaxStackRadius = 128;

        Span<byte> dstBytes = MemoryMarshal.AsBytes(dstPixels);
        ref byte dstRef = ref MemoryMarshal.GetReference(dstBytes);
        ref float ringBase = ref MemoryMarshal.GetArrayDataReference(ring);
        ref float kRef = ref MemoryMarshal.GetArrayDataReference(kernel1D);
        int centerRowOffset = centerSlot * rowStride;
        float centerWeight = Unsafe.Add(ref kRef, radius);
        int ringBaseX = ringXStart * 4;

        int[]? pooledOffsets = radius > MaxStackRadius ? ArrayPool<int>.Shared.Rent(radius * 2) : null;
        try
        {
            Span<int> upOffsets = pooledOffsets is not null ? pooledOffsets.AsSpan(0, radius) : stackalloc int[radius];
            Span<int> dnOffsets = pooledOffsets is not null ? pooledOffsets.AsSpan(radius, radius) : stackalloc int[radius];
            ref int upRef = ref MemoryMarshal.GetReference(upOffsets);
            ref int dnRef = ref MemoryMarshal.GetReference(dnOffsets);

            for (int k = 1; k <= radius; k++)
            {
                int upSlot = centerSlot - k;
                if (upSlot < 0) upSlot += kernelSize;
                int dnSlot = centerSlot + k;
                if (dnSlot >= kernelSize) dnSlot -= kernelSize;
                Unsafe.Add(ref upRef, k - 1) = upSlot * rowStride;
                Unsafe.Add(ref dnRef, k - 1) = dnSlot * rowStride;
            }

            int x = 0;
            int end = count;
            bool hasThreshold = threshold > 0;
            float thresholdF = threshold;

            if (Avx512F.IsSupported && BitConverter.IsLittleEndian && end - x >= 4)
            {
                var cw = Vector512.Create(centerWeight);
                var amountVec = Vector512.Create(amount);
                var threshVec = Vector512.Create(thresholdF);
                var minZero = Vector512.Create(0.0f);
                var max255 = Vector512.Create(255.0f);
                var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
                var aMask = Vector128.Create(0xFF000000u).AsByte();
                int simdEnd = end - 4;

                for (; x <= simdEnd; x += 4)
                {
                    int dOff = x * 4;
                    int fOff = ringBaseX + dOff;
                    Vector128<byte> origBytes = Vector128.LoadUnsafe(ref dstRef, (nuint)dOff);
                    Vector512<float> orig = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(origBytes));
                    Vector512<float> blurred = Vector512.LoadUnsafe(ref ringBase, (nuint)(centerRowOffset + fOff)) * cw;

                    for (int k = 1; k <= radius; k++)
                    {
                        var wk = Vector512.Create(Unsafe.Add(ref kRef, radius + k));
                        Vector512<float> top = Vector512.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref upRef, k - 1) + fOff));
                        Vector512<float> bot = Vector512.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref dnRef, k - 1) + fOff));
                        blurred = Avx512F.FusedMultiplyAdd(wk, top + bot, blurred);
                    }

                    Vector512<float> diff = orig - blurred;
                    if (hasThreshold)
                    {
                        Vector512<float> mask = Vector512.GreaterThanOrEqual(Vector512.Abs(diff), threshVec);
                        diff &= mask;
                    }

                    Vector512<float> outVec = Avx512F.FusedMultiplyAdd(amountVec, diff, orig);
                    outVec = Vector512.Min(Vector512.Max(outVec, minZero), max255);
                    Vector512<uint> ints = Avx512F.ConvertToVector512Int32WithTruncation(outVec).AsUInt32();
                    Vector256<ushort> u16 = Vector512.Narrow(ints, ints).GetLower();
                    Vector128<byte> packed = Vector256.Narrow(u16, u16).GetLower();
                    ((packed & rgbMask) | (origBytes & aMask)).StoreUnsafe(ref dstRef, (nuint)dOff);
                }
            }

            if (Avx2.IsSupported && Fma.IsSupported && BitConverter.IsLittleEndian && end - x >= 2)
            {
                var cw = Vector256.Create(centerWeight);
                var amountVec = Vector256.Create(amount);
                var threshVec = Vector256.Create(thresholdF);
                var minZero = Vector256.Create(0.0f);
                var max255 = Vector256.Create(255.0f);
                int simdEnd = end - 2;

                for (; x <= simdEnd; x += 2)
                {
                    int dOff = x * 4;
                    int fOff = ringBaseX + dOff;
                    ulong orig2Px = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref dstRef, dOff));
                    Vector256<float> orig = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(orig2Px).AsByte()));
                    Vector256<float> blurred = Vector256.LoadUnsafe(ref ringBase, (nuint)(centerRowOffset + fOff)) * cw;

                    for (int k = 1; k <= radius; k++)
                    {
                        var wk = Vector256.Create(Unsafe.Add(ref kRef, radius + k));
                        Vector256<float> top = Vector256.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref upRef, k - 1) + fOff));
                        Vector256<float> bot = Vector256.LoadUnsafe(ref ringBase, (nuint)(Unsafe.Add(ref dnRef, k - 1) + fOff));
                        blurred = Fma.MultiplyAdd(wk, top + bot, blurred);
                    }

                    Vector256<float> diff = orig - blurred;
                    if (hasThreshold)
                    {
                        Vector256<float> mask = Vector256.GreaterThanOrEqual(Vector256.Abs(diff), threshVec);
                        diff &= mask;
                    }

                    Vector256<float> outVec = Fma.MultiplyAdd(amountVec, diff, orig);
                    outVec = Vector256.Min(Vector256.Max(outVec, minZero), max255);
                    Vector256<uint> ints = Avx.ConvertToVector256Int32WithTruncation(outVec).AsUInt32();
                    Vector128<ushort> u16 = Vector256.Narrow(ints, ints).GetLower();
                    Vector128<byte> bytes = Vector128.Narrow(u16, u16);

                    ulong packed2Px = bytes.AsUInt64().GetElement(0);
                    ref ulong pxOut2 = ref Unsafe.As<byte, ulong>(ref Unsafe.Add(ref dstRef, dOff));
                    pxOut2 = (packed2Px & 0x00FFFFFF_00FFFFFFul) | (orig2Px & 0xFF000000_FF000000ul);
                }
            }

            for (; x < end; x++)
            {
                int dOff = x * 4;
                int fOff = ringBaseX + dOff;
                float sumR = Unsafe.Add(ref ringBase, centerRowOffset + fOff) * centerWeight;
                float sumG = Unsafe.Add(ref ringBase, centerRowOffset + fOff + 1) * centerWeight;
                float sumB = Unsafe.Add(ref ringBase, centerRowOffset + fOff + 2) * centerWeight;

                for (int k = 1; k <= radius; k++)
                {
                    float w = Unsafe.Add(ref kRef, radius + k);
                    int uOff = Unsafe.Add(ref upRef, k - 1) + fOff;
                    int dnOff = Unsafe.Add(ref dnRef, k - 1) + fOff;
                    sumR += (Unsafe.Add(ref ringBase, uOff) + Unsafe.Add(ref ringBase, dnOff)) * w;
                    sumG += (Unsafe.Add(ref ringBase, uOff + 1) + Unsafe.Add(ref ringBase, dnOff + 1)) * w;
                    sumB += (Unsafe.Add(ref ringBase, uOff + 2) + Unsafe.Add(ref ringBase, dnOff + 2)) * w;
                }

                float origR = Unsafe.Add(ref dstRef, dOff);
                float origG = Unsafe.Add(ref dstRef, dOff + 1);
                float origB = Unsafe.Add(ref dstRef, dOff + 2);

                float diffR = origR - sumR;
                float diffG = origG - sumG;
                float diffB = origB - sumB;

                if (hasThreshold)
                {
                    if (Math.Abs(diffR) < thresholdF) diffR = 0.0f;
                    if (Math.Abs(diffG) < thresholdF) diffG = 0.0f;
                    if (Math.Abs(diffB) < thresholdF) diffB = 0.0f;
                }

                Unsafe.Add(ref dstRef, dOff) = (byte)Math.Clamp(origR + amount * diffR, 0.0f, 255.0f);
                Unsafe.Add(ref dstRef, dOff + 1) = (byte)Math.Clamp(origG + amount * diffG, 0.0f, 255.0f);
                Unsafe.Add(ref dstRef, dOff + 2) = (byte)Math.Clamp(origB + amount * diffB, 0.0f, 255.0f);
            }
        }
        finally
        {
            if (pooledOffsets is not null)
                ArrayPool<int>.Shared.Return(pooledOffsets);
        }
    }

    public static void ApplySharpen3x3(ImageBuffer imageBuffer, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ValidateBorderMode(borderMode);

        int width = imageBuffer.Width;
        int height = imageBuffer.Height;
        var pixels = imageBuffer.Pixels;
        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < 3 || height < 3))
            return;

        var (bandCount, seams, bottomTail, tailStartRow) = PrepareBands(pixels, width, height, 1, borderMode,
            out int interiorStart, out int interiorRows, out int rowsPerBand, out int remainderRows);
        if (bandCount == 0)
            return;

        try
        {
            if (bandCount == 1)
            {
                ProcessSharpenBand(pixels, null, bottomTail, tailStartRow, width, height, borderMode, bandIndex: 0, bandCount: 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessSharpenBand(pixels, seams, bottomTail, tailStartRow, width, height, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ReturnBands(seams, bottomTail);
        }
    }

    private static void ProcessSharpenBand(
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
            var r0 = ring.AsSpan(0, width);
            var r1 = ring.AsSpan(width, width);
            var r2 = ring.AsSpan(width * 2, width);

            GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0 - 1, out _).CopyTo(r0);
            GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0, out _).CopyTo(r1);

            for (int y = y0; y < y1; y++)
            {
                GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y + 1, out _).CopyTo(r2);
                var dstRow = pixels.AsSpan(y * width, width);

                CombineSharpenRow(r0, r1, r2, dstRow, width, borderMode);

                var tmp = r0;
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

    private static void CombineSharpenRow(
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
            WriteSharpenBorderPixel(ref topRef, ref midRef, ref botRef, ref dstRef, 0, width, borderMode);
            if (width > 1)
                WriteSharpenBorderPixel(ref topRef, ref midRef, ref botRef, ref dstRef, width - 1, width, borderMode);
        }

        int x = 1;
        int end = width - 1;

        if (Avx512BW.IsSupported && BitConverter.IsLittleEndian && end - x >= 8)
        {
            var five = Vector512.Create((short)5);
            var zero = Vector512<short>.Zero;
            var max255 = Vector512.Create((short)255);
            var rgbMask = Vector256.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector256.Create(0xFF000000u).AsByte();
            int simdEnd = end - 8;

            for (; x <= simdEnd; x += 8)
            {
                int offset = x * 4;
                Vector256<byte> orig = Vector256.LoadUnsafe(ref midRef, (nuint)offset);
                Vector512<short> center = Avx512BW.ConvertToVector512Int16(orig);
                Vector512<short> top = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref topRef, (nuint)offset));
                Vector512<short> bot = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref botRef, (nuint)offset));
                Vector512<short> left = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref midRef, (nuint)(offset - 4)));
                Vector512<short> right = Avx512BW.ConvertToVector512Int16(Vector256.LoadUnsafe(ref midRef, (nuint)(offset + 4)));

                Vector512<short> res = center * five - (top + bot + left + right);
                res = Vector512.Min(Vector512.Max(res, zero), max255);
                Vector256<byte> packed = Vector512.Narrow(res.AsUInt16(), res.AsUInt16()).GetLower();
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 4)
        {
            var five = Vector256.Create((short)5);
            var zero = Vector256<short>.Zero;
            var max255 = Vector256.Create((short)255);
            var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
            var aMask = Vector128.Create(0xFF000000u).AsByte();
            int simdEnd = end - 4;

            for (; x <= simdEnd; x += 4)
            {
                int offset = x * 4;
                Vector128<byte> orig = Vector128.LoadUnsafe(ref midRef, (nuint)offset);
                Vector256<short> center = Avx2.ConvertToVector256Int16(orig);
                Vector256<short> top = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref topRef, (nuint)offset));
                Vector256<short> bot = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref botRef, (nuint)offset));
                Vector256<short> left = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref midRef, (nuint)(offset - 4)));
                Vector256<short> right = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref midRef, (nuint)(offset + 4)));

                Vector256<short> res = center * five - (top + bot + left + right);
                res = Vector256.Min(Vector256.Max(res, zero), max255);
                Vector128<byte> packed = Vector256.Narrow(res.AsUInt16(), res.AsUInt16()).GetLower();
                ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)offset);
            }
        }

        for (; x < end; x++)
        {
            int u = x * 4;
            int r = 5 * Unsafe.Add(ref midRef, u)
                  - (Unsafe.Add(ref topRef, u) + Unsafe.Add(ref botRef, u) + Unsafe.Add(ref midRef, u - 4) + Unsafe.Add(ref midRef, u + 4));
            int g = 5 * Unsafe.Add(ref midRef, u + 1)
                  - (Unsafe.Add(ref topRef, u + 1) + Unsafe.Add(ref botRef, u + 1) + Unsafe.Add(ref midRef, u - 3) + Unsafe.Add(ref midRef, u + 5));
            int b = 5 * Unsafe.Add(ref midRef, u + 2)
                  - (Unsafe.Add(ref topRef, u + 2) + Unsafe.Add(ref botRef, u + 2) + Unsafe.Add(ref midRef, u - 2) + Unsafe.Add(ref midRef, u + 6));

            Unsafe.Add(ref dstRef, u) = (byte)Math.Clamp(r, 0, 255);
            Unsafe.Add(ref dstRef, u + 1) = (byte)Math.Clamp(g, 0, 255);
            Unsafe.Add(ref dstRef, u + 2) = (byte)Math.Clamp(b, 0, 255);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteSharpenBorderPixel(
        ref byte topRef,
        ref byte midRef,
        ref byte botRef,
        ref byte dstRef,
        int x,
        int width,
        BorderMode borderMode)
    {
        int u = x * 4;
        int lu = MapCoordinate(x - 1, width, borderMode) * 4;
        int ru = MapCoordinate(x + 1, width, borderMode) * 4;

        int r = 5 * Unsafe.Add(ref midRef, u)
              - (Unsafe.Add(ref topRef, u) + Unsafe.Add(ref botRef, u) + Unsafe.Add(ref midRef, lu) + Unsafe.Add(ref midRef, ru));
        int g = 5 * Unsafe.Add(ref midRef, u + 1)
              - (Unsafe.Add(ref topRef, u + 1) + Unsafe.Add(ref botRef, u + 1) + Unsafe.Add(ref midRef, lu + 1) + Unsafe.Add(ref midRef, ru + 1));
        int b = 5 * Unsafe.Add(ref midRef, u + 2)
              - (Unsafe.Add(ref topRef, u + 2) + Unsafe.Add(ref botRef, u + 2) + Unsafe.Add(ref midRef, lu + 2) + Unsafe.Add(ref midRef, ru + 2));

        Unsafe.Add(ref dstRef, u) = (byte)Math.Clamp(r, 0, 255);
        Unsafe.Add(ref dstRef, u + 1) = (byte)Math.Clamp(g, 0, 255);
        Unsafe.Add(ref dstRef, u + 2) = (byte)Math.Clamp(b, 0, 255);
    }

    public static void ApplySobel3x3(ImageBuffer imageBuffer, BorderMode borderMode = BorderMode.Reflect)
    {
        ArgumentNullException.ThrowIfNull(imageBuffer);
        ValidateBorderMode(borderMode);

        int width = imageBuffer.Width;
        int height = imageBuffer.Height;
        var pixels = imageBuffer.Pixels;
        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            return;
        if (borderMode == BorderMode.Preserve && (width < 3 || height < 3))
            return;

        var (bandCount, seams, bottomTail, tailStartRow) = PrepareBands(pixels, width, height, 1, borderMode,
            out int interiorStart, out int interiorRows, out int rowsPerBand, out int remainderRows);
        if (bandCount == 0)
            return;

        try
        {
            if (bandCount == 1)
            {
                ProcessSobelBand(pixels, null, bottomTail, tailStartRow, width, height, borderMode, bandIndex: 0, bandCount: 1, interiorStart, interiorStart + interiorRows);
            }
            else
            {
                Parallel.For(0, bandCount, bandIndex =>
                {
                    GetBandBounds(bandIndex, interiorStart, rowsPerBand, remainderRows, out int y0, out int y1);
                    ProcessSobelBand(pixels, seams, bottomTail, tailStartRow, width, height, borderMode, bandIndex, bandCount, y0, y1);
                });
            }
        }
        finally
        {
            ReturnBands(seams, bottomTail);
        }
    }

    private static void ProcessSobelBand(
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
        short[] ring = ArrayPool<short>.Shared.Rent(width * 3);
        try
        {
            var g0 = ring.AsSpan(0, width);
            var g1 = ring.AsSpan(width, width);
            var g2 = ring.AsSpan(width * 2, width);

            ComputeGrayscaleRow(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0 - 1, out _), g0, width);
            ComputeGrayscaleRow(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y0, out _), g1, width);

            for (int y = y0; y < y1; y++)
            {
                ComputeGrayscaleRow(GetSourceRow(pixels, seams, bottomTail, tailStartRow, width, height, 1, borderMode, bandIndex, bandCount, y0, y1, y + 1, out _), g2, width);
                var dstRow = pixels.AsSpan(y * width, width);

                CombineSobelRow(g0, g1, g2, dstRow, width, borderMode);

                var tmp = g0;
                g0 = g1;
                g1 = g2;
                g2 = tmp;
            }
        }
        finally
        {
            ArrayPool<short>.Shared.Return(ring);
        }
    }

    private static void ComputeGrayscaleRow(ReadOnlySpan<PixelData> srcRow, Span<short> dstGray, int width)
    {
        ref short dstRef = ref MemoryMarshal.GetReference(dstGray);

        if (BitConverter.IsLittleEndian)
        {
            ReadOnlySpan<uint> srcU32 = MemoryMarshal.Cast<PixelData, uint>(srcRow);
            ref uint srcRef = ref MemoryMarshal.GetReference(srcU32);
            int x = 0;
            int unrolledEnd = width - 4;

            for (; x <= unrolledEnd; x += 4)
            {
                uint p0 = Unsafe.Add(ref srcRef, x);
                uint p1 = Unsafe.Add(ref srcRef, x + 1);
                uint p2 = Unsafe.Add(ref srcRef, x + 2);
                uint p3 = Unsafe.Add(ref srcRef, x + 3);

                Unsafe.Add(ref dstRef, x) = (short)((9798u * (p0 & 0xFFu) + 19235u * ((p0 >> 8) & 0xFFu) + 3735u * ((p0 >> 16) & 0xFFu)) >> 15);
                Unsafe.Add(ref dstRef, x + 1) = (short)((9798u * (p1 & 0xFFu) + 19235u * ((p1 >> 8) & 0xFFu) + 3735u * ((p1 >> 16) & 0xFFu)) >> 15);
                Unsafe.Add(ref dstRef, x + 2) = (short)((9798u * (p2 & 0xFFu) + 19235u * ((p2 >> 8) & 0xFFu) + 3735u * ((p2 >> 16) & 0xFFu)) >> 15);
                Unsafe.Add(ref dstRef, x + 3) = (short)((9798u * (p3 & 0xFFu) + 19235u * ((p3 >> 8) & 0xFFu) + 3735u * ((p3 >> 16) & 0xFFu)) >> 15);
            }

            for (; x < width; x++)
            {
                uint p = Unsafe.Add(ref srcRef, x);
                Unsafe.Add(ref dstRef, x) = (short)((9798u * (p & 0xFFu) + 19235u * ((p >> 8) & 0xFFu) + 3735u * ((p >> 16) & 0xFFu)) >> 15);
            }
        }
        else
        {
            for (int x = 0; x < width; x++)
            {
                var p = srcRow[x];
                Unsafe.Add(ref dstRef, x) = (short)((9798u * p.R + 19235u * p.G + 3735u * p.B) >> 15);
            }
        }
    }

    private static void CombineSobelRow(
        ReadOnlySpan<short> g0,
        ReadOnlySpan<short> g1,
        ReadOnlySpan<short> g2,
        Span<PixelData> dstRow,
        int width,
        BorderMode borderMode)
    {
        ref short r0 = ref MemoryMarshal.GetReference(g0);
        ref short r1 = ref MemoryMarshal.GetReference(g1);
        ref short r2 = ref MemoryMarshal.GetReference(g2);
        Span<byte> dstBytes = MemoryMarshal.AsBytes(dstRow);
        ref byte dstRef = ref MemoryMarshal.GetReference(dstBytes);

        if (borderMode != BorderMode.Preserve)
        {
            WriteSobelBorderPixel(ref r0, ref r1, ref r2, ref dstRef, 0, width, borderMode);
            if (width > 1)
                WriteSobelBorderPixel(ref r0, ref r1, ref r2, ref dstRef, width - 1, width, borderMode);
        }

        int x = 1;
        int end = width - 1;

        if (Avx2.IsSupported && BitConverter.IsLittleEndian && end - x >= 8)
        {
            var max255F = Vector256.Create(255.0f);
            var aMask = Vector256.Create(0xFF000000u);
            ref uint dstU32 = ref Unsafe.As<byte, uint>(ref dstRef);
            int simdEnd = end - 8;

            for (; x <= simdEnd; x += 8)
            {
                Vector128<short> tl = Vector128.LoadUnsafe(ref r0, (nuint)(x - 1));
                Vector128<short> t = Vector128.LoadUnsafe(ref r0, (nuint)x);
                Vector128<short> tr = Vector128.LoadUnsafe(ref r0, (nuint)(x + 1));
                Vector128<short> l = Vector128.LoadUnsafe(ref r1, (nuint)(x - 1));
                Vector128<short> r = Vector128.LoadUnsafe(ref r1, (nuint)(x + 1));
                Vector128<short> bl = Vector128.LoadUnsafe(ref r2, (nuint)(x - 1));
                Vector128<short> b = Vector128.LoadUnsafe(ref r2, (nuint)x);
                Vector128<short> br = Vector128.LoadUnsafe(ref r2, (nuint)(x + 1));

                Vector128<short> gx = (tr - tl) + ((r - l) << 1) + (br - bl);
                Vector128<short> gy = (bl - tl) + ((b - t) << 1) + (br - tr);

                Vector256<float> fgx = Avx.ConvertToVector256Single(Avx2.ConvertToVector256Int32(gx));
                Vector256<float> fgy = Avx.ConvertToVector256Single(Avx2.ConvertToVector256Int32(gy));
                Vector256<float> magF = Vector256.Min(Vector256.Sqrt(fgx * fgx + fgy * fgy), max255F);
                Vector256<uint> mag = Avx.ConvertToVector256Int32WithTruncation(magF).AsUInt32();

                Vector256<uint> rgb = mag | (mag << 8) | (mag << 16);
                Vector256<uint> orig = Vector256.LoadUnsafe(ref dstU32, (nuint)x);
                (rgb | (orig & aMask)).StoreUnsafe(ref dstU32, (nuint)x);
            }
        }

        for (; x < end; x++)
        {
            int tl = Unsafe.Add(ref r0, x - 1);
            int t = Unsafe.Add(ref r0, x);
            int tr = Unsafe.Add(ref r0, x + 1);
            int l = Unsafe.Add(ref r1, x - 1);
            int r = Unsafe.Add(ref r1, x + 1);
            int bl = Unsafe.Add(ref r2, x - 1);
            int b = Unsafe.Add(ref r2, x);
            int br = Unsafe.Add(ref r2, x + 1);

            int gx = -tl + tr - 2 * l + 2 * r - bl + br;
            int gy = -tl - 2 * t - tr + bl + 2 * b + br;
            byte mag = (byte)Math.Min(255, (int)MathF.Sqrt(gx * gx + gy * gy));

            int u = x * 4;
            Unsafe.Add(ref dstRef, u) = mag;
            Unsafe.Add(ref dstRef, u + 1) = mag;
            Unsafe.Add(ref dstRef, u + 2) = mag;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteSobelBorderPixel(
        ref short r0,
        ref short r1,
        ref short r2,
        ref byte dstRef,
        int x,
        int width,
        BorderMode borderMode)
    {
        int lx = MapCoordinate(x - 1, width, borderMode);
        int rx = MapCoordinate(x + 1, width, borderMode);

        int tl = Unsafe.Add(ref r0, lx);
        int t = Unsafe.Add(ref r0, x);
        int tr = Unsafe.Add(ref r0, rx);
        int l = Unsafe.Add(ref r1, lx);
        int r = Unsafe.Add(ref r1, rx);
        int bl = Unsafe.Add(ref r2, lx);
        int b = Unsafe.Add(ref r2, x);
        int br = Unsafe.Add(ref r2, rx);

        int gx = -tl + tr - 2 * l + 2 * r - bl + br;
        int gy = -tl - 2 * t - tr + bl + 2 * b + br;
        byte mag = (byte)Math.Min(255, (int)MathF.Sqrt(gx * gx + gy * gy));

        int u = x * 4;
        Unsafe.Add(ref dstRef, u) = mag;
        Unsafe.Add(ref dstRef, u + 1) = mag;
        Unsafe.Add(ref dstRef, u + 2) = mag;
    }
}
