using PixelSimd.Filters;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PixelSimd;

internal delegate void PixelSliceAction(Span<PixelData> slice);

internal delegate void PixelSliceAction<in TState>(Span<PixelData> slice, TState state);

/// <summary>
/// Provides SIMD-accelerated (AVX-512, AVX2, Vector128) point operations over <see cref="PixelData"/> spans.
/// </summary>
public static class PixelOperations
{
    // Below 65,536 pixels (e.g. 256x256), single-threaded SIMD finishes faster than Parallel.For scheduling overhead.
    internal const int ParallelPixelThreshold = 65_536;
    private const int ChunkAlignment = 16; // 64 bytes = 1 Vector512<uint> / cache line

    internal static void ForEachSlice(PixelData[] pixels, PixelSliceAction action) =>
        ForEachSlice(pixels, pixels.Length, action);

    internal static void ForEachSlice(PixelData[] pixels, int length, PixelSliceAction action)
    {
        if (length <= 0)
            return;

        if (length < ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            action(pixels.AsSpan(0, length));
            return;
        }

        int partitions = Math.Min(Environment.ProcessorCount, length / (ParallelPixelThreshold / 2));
        if (partitions <= 1)
        {
            action(pixels.AsSpan(0, length));
            return;
        }

        int chunkSize = ((length + partitions - 1) / partitions + (ChunkAlignment - 1)) & ~(ChunkAlignment - 1);
        int chunkCount = (length + chunkSize - 1) / chunkSize;

        Parallel.For(0, chunkCount, chunkIndex =>
        {
            int start = chunkIndex * chunkSize;
            int count = Math.Min(chunkSize, length - start);
            action(pixels.AsSpan(start, count));
        });
    }

    internal static void ForEachSlice<TState>(PixelData[] pixels, TState state, PixelSliceAction<TState> action) =>
        ForEachSlice(pixels, pixels.Length, state, action);

    internal static void ForEachSlice<TState>(PixelData[] pixels, int length, TState state, PixelSliceAction<TState> action)
    {
        if (length <= 0)
            return;

        if (length < ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            action(pixels.AsSpan(0, length), state);
            return;
        }

        int partitions = Math.Min(Environment.ProcessorCount, length / (ParallelPixelThreshold / 2));
        if (partitions <= 1)
        {
            action(pixels.AsSpan(0, length), state);
            return;
        }

        int chunkSize = ((length + partitions - 1) / partitions + (ChunkAlignment - 1)) & ~(ChunkAlignment - 1);
        int chunkCount = (length + chunkSize - 1) / chunkSize;

        Parallel.For(0, chunkCount, chunkIndex =>
        {
            int start = chunkIndex * chunkSize;
            int count = Math.Min(chunkSize, length - start);
            action(pixels.AsSpan(start, count), state);
        });
    }

    /// <summary>
    /// Inverts the R, G, and B channels of each pixel in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    public static void ApplyNegative(Span<PixelData> pixels) =>
        ApplyXorMask(pixels, 0x00FFFFFFu);

    /// <summary>
    /// Converts each pixel in <paramref name="pixels"/> to Rec. 601 grayscale in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    public static void ApplyGrayscale(Span<PixelData> pixels)
    {
        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < pixels.Length; k++)
            {
                PixelData p = pixels[k];
                byte g = ColorCalculator.ToGrayscale(p);
                pixels[k] = new PixelData(g, g, g, p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int len = data.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            var cMask = Vector512.Create(0xFFu);
            var aMask = Vector512.Create(0xFF000000u);
            var wR = Vector512.Create(9798u);
            var wG = Vector512.Create(19235u);
            var wB = Vector512.Create(3735u);
            var splat = Vector512.Create(0x00010101u);

            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> px = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                Vector512<uint> r = px & cMask;
                Vector512<uint> g = (px >> 8) & cMask;
                Vector512<uint> b = (px >> 16) & cMask;
                Vector512<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                ((px & aMask) | (gray * splat)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && i <= len - Vector256<uint>.Count)
        {
            var cMask = Vector256.Create(0xFFu);
            var aMask = Vector256.Create(0xFF000000u);
            var wR = Vector256.Create(9798u);
            var wG = Vector256.Create(19235u);
            var wB = Vector256.Create(3735u);
            var splat = Vector256.Create(0x00010101u);

            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> px = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                Vector256<uint> r = px & cMask;
                Vector256<uint> g = (px >> 8) & cMask;
                Vector256<uint> b = (px >> 16) & cMask;
                Vector256<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                ((px & aMask) | (gray * splat)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - Vector128<uint>.Count)
        {
            var cMask = Vector128.Create(0xFFu);
            var aMask = Vector128.Create(0xFF000000u);
            var wR = Vector128.Create(9798u);
            var wG = Vector128.Create(19235u);
            var wB = Vector128.Create(3735u);
            var splat = Vector128.Create(0x00010101u);

            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> px = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                Vector128<uint> r = px & cMask;
                Vector128<uint> g = (px >> 8) & cMask;
                Vector128<uint> b = (px >> 16) & cMask;
                Vector128<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                ((px & aMask) | (gray * splat)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint pxRef = ref Unsafe.Add(ref ptr, i);
            uint px = pxRef;
            uint r = px & 0xFFu;
            uint g = (px >> 8) & 0xFFu;
            uint b = (px >> 16) & 0xFFu;
            uint gray = (9798u * r + 19235u * g + 3735u * b) >> 15;
            pxRef = (px & 0xFF000000u) | (gray * 0x00010101u);
        }
    }

    /// <summary>
    /// Applies a sepia tone matrix to each pixel in <paramref name="pixels"/> in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    public static void ApplySepia(Span<PixelData> pixels)
    {
        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < pixels.Length; k++)
            {
                PixelData p = pixels[k];
                uint nr = Math.Min(255u, (12878u * p.R + 25199u * p.G + 6193u * p.B) >> 15);
                uint ng = Math.Min(255u, (11436u * p.R + 22479u * p.G + 5505u * p.B) >> 15);
                uint nb = Math.Min(255u, (8913u * p.R + 17498u * p.G + 4293u * p.B) >> 15);
                pixels[k] = new PixelData((byte)nr, (byte)ng, (byte)nb, p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int len = data.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            var cMask = Vector512.Create(0xFFu);
            var aMask = Vector512.Create(0xFF000000u);
            var max255 = Vector512.Create(255u);
            var r0 = Vector512.Create(12878u); var r1 = Vector512.Create(25199u); var r2 = Vector512.Create(6193u);
            var g0 = Vector512.Create(11436u); var g1 = Vector512.Create(22479u); var g2 = Vector512.Create(5505u);
            var b0 = Vector512.Create(8913u);  var b1 = Vector512.Create(17498u); var b2 = Vector512.Create(4293u);

            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> px = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                Vector512<uint> r = px & cMask;
                Vector512<uint> g = (px >> 8) & cMask;
                Vector512<uint> b = (px >> 16) & cMask;
                Vector512<uint> nr = Vector512.Min((r * r0 + g * r1 + b * r2) >> 15, max255);
                Vector512<uint> ng = Vector512.Min((r * g0 + g * g1 + b * g2) >> 15, max255);
                Vector512<uint> nb = Vector512.Min((r * b0 + g * b1 + b * b2) >> 15, max255);
                ((px & aMask) | nr | (ng << 8) | (nb << 16)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && i <= len - Vector256<uint>.Count)
        {
            var cMask = Vector256.Create(0xFFu);
            var aMask = Vector256.Create(0xFF000000u);
            var max255 = Vector256.Create(255u);
            var r0 = Vector256.Create(12878u); var r1 = Vector256.Create(25199u); var r2 = Vector256.Create(6193u);
            var g0 = Vector256.Create(11436u); var g1 = Vector256.Create(22479u); var g2 = Vector256.Create(5505u);
            var b0 = Vector256.Create(8913u);  var b1 = Vector256.Create(17498u); var b2 = Vector256.Create(4293u);

            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> px = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                Vector256<uint> r = px & cMask;
                Vector256<uint> g = (px >> 8) & cMask;
                Vector256<uint> b = (px >> 16) & cMask;
                Vector256<uint> nr = Vector256.Min((r * r0 + g * r1 + b * r2) >> 15, max255);
                Vector256<uint> ng = Vector256.Min((r * g0 + g * g1 + b * g2) >> 15, max255);
                Vector256<uint> nb = Vector256.Min((r * b0 + g * b1 + b * b2) >> 15, max255);
                ((px & aMask) | nr | (ng << 8) | (nb << 16)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - Vector128<uint>.Count)
        {
            var cMask = Vector128.Create(0xFFu);
            var aMask = Vector128.Create(0xFF000000u);
            var max255 = Vector128.Create(255u);
            var r0 = Vector128.Create(12878u); var r1 = Vector128.Create(25199u); var r2 = Vector128.Create(6193u);
            var g0 = Vector128.Create(11436u); var g1 = Vector128.Create(22479u); var g2 = Vector128.Create(5505u);
            var b0 = Vector128.Create(8913u);  var b1 = Vector128.Create(17498u); var b2 = Vector128.Create(4293u);

            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> px = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                Vector128<uint> r = px & cMask;
                Vector128<uint> g = (px >> 8) & cMask;
                Vector128<uint> b = (px >> 16) & cMask;
                Vector128<uint> nr = Vector128.Min((r * r0 + g * r1 + b * r2) >> 15, max255);
                Vector128<uint> ng = Vector128.Min((r * g0 + g * g1 + b * g2) >> 15, max255);
                Vector128<uint> nb = Vector128.Min((r * b0 + g * b1 + b * b2) >> 15, max255);
                ((px & aMask) | nr | (ng << 8) | (nb << 16)).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint pxRef = ref Unsafe.Add(ref ptr, i);
            uint px = pxRef;
            uint r = px & 0xFFu;
            uint g = (px >> 8) & 0xFFu;
            uint b = (px >> 16) & 0xFFu;
            uint nr = Math.Min(255u, (12878u * r + 25199u * g + 6193u * b) >> 15);
            uint ng = Math.Min(255u, (11436u * r + 22479u * g + 5505u * b) >> 15);
            uint nb = Math.Min(255u, (8913u * r + 17498u * g + 4293u * b) >> 15);
            pxRef = (px & 0xFF000000u) | nr | (ng << 8) | (nb << 16);
        }
    }

    /// <summary>
    /// Applies a bitwise AND channel mask to each pixel in <paramref name="pixels"/> in place.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="leMask">Little-endian 32-bit RGBA mask (e.g., <c>0xFF0000FFu</c> for red + alpha).</param>
    public static void ApplyChannelMask(Span<PixelData> pixels, uint leMask) =>
        ApplyAndMask(pixels, leMask);

    /// <summary>
    /// Isolates the specified RGB channel in <paramref name="pixels"/> in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="channel">The color channel to preserve.</param>
    public static void ApplyChannelMask(Span<PixelData> pixels, ChannelSelector channel)
    {
        uint mask = GetChannelMask(channel);
        if (mask != 0u)
            ApplyAndMask(pixels, mask);
    }

    internal static uint GetChannelMask(ChannelSelector channel) => channel switch
    {
        ChannelSelector.R => 0xFF0000FFu,
        ChannelSelector.G => 0xFF00FF00u,
        ChannelSelector.B => 0xFFFF0000u,
        _ => 0u
    };

    /// <summary>
    /// Swaps or permutes the R, G, and B channels of each pixel according to a little-endian shuffle pattern.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="lePixelShufflePattern">Little-endian 4-byte channel index pattern (e.g., <c>0x03000102u</c> swaps R and B).</param>
    public static void ApplySwapChannels(Span<PixelData> pixels, uint lePixelShufflePattern) =>
        ShuffleChannels(pixels, lePixelShufflePattern);

    /// <summary>
    /// Swaps a pair of RGB channels in <paramref name="pixels"/> in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="mode">The channel pair to swap.</param>
    public static void ApplySwapChannels(Span<PixelData> pixels, SwapMode mode)
    {
        uint pattern = GetSwapPattern(mode);
        if (pattern != 0u)
            ShuffleChannels(pixels, pattern);
    }

    internal static uint GetSwapPattern(SwapMode mode) => mode switch
    {
        SwapMode.RB => 0x03000102u,
        SwapMode.RG => 0x03020001u,
        SwapMode.GB => 0x03010200u,
        _ => 0u
    };

    /// <summary>
    /// Binarizes each pixel in <paramref name="pixels"/> in place against <paramref name="threshold"/> based on Rec. 601 luminance, preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="threshold">Luminance threshold in the range 0-255; pixels below become black (0), others white (255).</param>
    public static void ApplyBinaryThreshold(Span<PixelData> pixels, int threshold)
    {
        uint uthreshold = (uint)threshold;
        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < pixels.Length; k++)
            {
                PixelData p = pixels[k];
                byte val = ColorCalculator.ToGrayscale(p) < uthreshold ? (byte)0 : (byte)255;
                pixels[k] = new PixelData(val, val, val, p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int len = data.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            var cMask = Vector512.Create(0xFFu);
            var aMask = Vector512.Create(0xFF000000u);
            var whiteRgb = Vector512.Create(0x00FFFFFFu);
            var thresh = Vector512.Create(uthreshold);
            var wR = Vector512.Create(9798u);
            var wG = Vector512.Create(19235u);
            var wB = Vector512.Create(3735u);

            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> px = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                Vector512<uint> r = px & cMask;
                Vector512<uint> g = (px >> 8) & cMask;
                Vector512<uint> b = (px >> 16) & cMask;
                Vector512<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                Vector512<uint> rgb = Vector512.GreaterThanOrEqual(gray, thresh) & whiteRgb;
                ((px & aMask) | rgb).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && i <= len - Vector256<uint>.Count)
        {
            var cMask = Vector256.Create(0xFFu);
            var aMask = Vector256.Create(0xFF000000u);
            var whiteRgb = Vector256.Create(0x00FFFFFFu);
            var thresh = Vector256.Create(uthreshold);
            var wR = Vector256.Create(9798u);
            var wG = Vector256.Create(19235u);
            var wB = Vector256.Create(3735u);

            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> px = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                Vector256<uint> r = px & cMask;
                Vector256<uint> g = (px >> 8) & cMask;
                Vector256<uint> b = (px >> 16) & cMask;
                Vector256<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                Vector256<uint> rgb = Vector256.GreaterThanOrEqual(gray, thresh) & whiteRgb;
                ((px & aMask) | rgb).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - Vector128<uint>.Count)
        {
            var cMask = Vector128.Create(0xFFu);
            var aMask = Vector128.Create(0xFF000000u);
            var whiteRgb = Vector128.Create(0x00FFFFFFu);
            var thresh = Vector128.Create(uthreshold);
            var wR = Vector128.Create(9798u);
            var wG = Vector128.Create(19235u);
            var wB = Vector128.Create(3735u);

            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> px = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                Vector128<uint> r = px & cMask;
                Vector128<uint> g = (px >> 8) & cMask;
                Vector128<uint> b = (px >> 16) & cMask;
                Vector128<uint> gray = (r * wR + g * wG + b * wB) >> 15;
                Vector128<uint> rgb = Vector128.GreaterThanOrEqual(gray, thresh) & whiteRgb;
                ((px & aMask) | rgb).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint pxRef = ref Unsafe.Add(ref ptr, i);
            uint px = pxRef;
            uint r = px & 0xFFu;
            uint g = (px >> 8) & 0xFFu;
            uint b = (px >> 16) & 0xFFu;
            uint gray = (9798u * r + 19235u * g + 3735u * b) >> 15;
            uint rgb = gray < uthreshold ? 0u : 0x00FFFFFFu;
            pxRef = (px & 0xFF000000u) | rgb;
        }
    }

    /// <summary>
    /// Accumulates a 256-bin Rec. 601 grayscale histogram from <paramref name="pixels"/> into <paramref name="histogram"/>.
    /// </summary>
    /// <param name="pixels">The source pixel span.</param>
    /// <param name="histogram">The destination histogram span (must have a length of at least 256).</param>
    [SkipLocalsInit]
    public static void AccumulateHistogram(ReadOnlySpan<PixelData> pixels, Span<int> histogram)
    {
        if (histogram.Length < 256)
            throw new ArgumentException("Histogram span must have a length of at least 256.", nameof(histogram));

        if (pixels.IsEmpty)
            return;

        // 4 independent 256-bin lanes avoid store-to-load forwarding stalls on smooth regions.
        Span<int> lanes = stackalloc int[256 * 4];
        lanes.Clear();
        ref int h0 = ref MemoryMarshal.GetReference(lanes);
        ref int h1 = ref Unsafe.Add(ref h0, 256);
        ref int h2 = ref Unsafe.Add(ref h0, 512);
        ref int h3 = ref Unsafe.Add(ref h0, 768);

        if (BitConverter.IsLittleEndian)
        {
            ReadOnlySpan<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
            ref uint ptr = ref MemoryMarshal.GetReference(data);
            int len = data.Length;
            int i = 0;

            for (; i <= len - 4; i += 4)
            {
                uint p0 = Unsafe.Add(ref ptr, i);
                uint p1 = Unsafe.Add(ref ptr, i + 1);
                uint p2 = Unsafe.Add(ref ptr, i + 2);
                uint p3 = Unsafe.Add(ref ptr, i + 3);

                uint g0 = (9798u * (p0 & 0xFFu) + 19235u * ((p0 >> 8) & 0xFFu) + 3735u * ((p0 >> 16) & 0xFFu)) >> 15;
                uint g1 = (9798u * (p1 & 0xFFu) + 19235u * ((p1 >> 8) & 0xFFu) + 3735u * ((p1 >> 16) & 0xFFu)) >> 15;
                uint g2 = (9798u * (p2 & 0xFFu) + 19235u * ((p2 >> 8) & 0xFFu) + 3735u * ((p2 >> 16) & 0xFFu)) >> 15;
                uint g3 = (9798u * (p3 & 0xFFu) + 19235u * ((p3 >> 8) & 0xFFu) + 3735u * ((p3 >> 16) & 0xFFu)) >> 15;

                Unsafe.Add(ref h0, (nuint)g0)++;
                Unsafe.Add(ref h1, (nuint)g1)++;
                Unsafe.Add(ref h2, (nuint)g2)++;
                Unsafe.Add(ref h3, (nuint)g3)++;
            }

            for (; i < len; i++)
            {
                uint p = Unsafe.Add(ref ptr, i);
                uint g = (9798u * (p & 0xFFu) + 19235u * ((p >> 8) & 0xFFu) + 3735u * ((p >> 16) & 0xFFu)) >> 15;
                Unsafe.Add(ref h0, (nuint)g)++;
            }
        }
        else
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                byte g = ColorCalculator.ToGrayscale(pixels[i]);
                Unsafe.Add(ref h0, g)++;
            }
        }

        ref int dst = ref MemoryMarshal.GetReference(histogram);
        if (Vector512.IsHardwareAccelerated)
        {
            for (int b = 0; b < 256; b += Vector512<int>.Count)
            {
                var sum = Vector512.LoadUnsafe(ref dst, (nuint)b)
                        + Vector512.LoadUnsafe(ref h0, (nuint)b)
                        + Vector512.LoadUnsafe(ref h1, (nuint)b)
                        + Vector512.LoadUnsafe(ref h2, (nuint)b)
                        + Vector512.LoadUnsafe(ref h3, (nuint)b);
                sum.StoreUnsafe(ref dst, (nuint)b);
            }
        }
        else if (Vector256.IsHardwareAccelerated)
        {
            for (int b = 0; b < 256; b += Vector256<int>.Count)
            {
                var sum = Vector256.LoadUnsafe(ref dst, (nuint)b)
                        + Vector256.LoadUnsafe(ref h0, (nuint)b)
                        + Vector256.LoadUnsafe(ref h1, (nuint)b)
                        + Vector256.LoadUnsafe(ref h2, (nuint)b)
                        + Vector256.LoadUnsafe(ref h3, (nuint)b);
                sum.StoreUnsafe(ref dst, (nuint)b);
            }
        }
        else
        {
            for (int b = 0; b < 256; b++)
                Unsafe.Add(ref dst, b) += Unsafe.Add(ref h0, b) + Unsafe.Add(ref h1, b) + Unsafe.Add(ref h2, b) + Unsafe.Add(ref h3, b);
        }
    }

    /// <summary>
    /// Applies a 256-entry lookup table to the R, G, and B channels of each pixel in <paramref name="pixels"/> in place while preserving alpha.
    /// </summary>
    /// <param name="pixels">The pixel span to modify in place.</param>
    /// <param name="lut">The 256-entry lookup table.</param>
    public static void ApplyLut(Span<PixelData> pixels, ReadOnlySpan<byte> lut)
    {
        if (lut.Length < 256)
            throw new ArgumentException("Lookup table must have a length of at least 256.", nameof(lut));

        if (pixels.IsEmpty)
            return;

        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < pixels.Length; k++)
            {
                PixelData p = pixels[k];
                pixels[k] = new PixelData(lut[p.R], lut[p.G], lut[p.B], p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        ref byte lutRef = ref MemoryMarshal.GetReference(lut);
        int len = data.Length;
        int i = 0;

#if NET9_0_OR_GREATER
        if (Avx512Vbmi.IsSupported && len >= 16)
        {
            Vector512<byte> t0 = Vector512.LoadUnsafe(ref lutRef, 0);
            Vector512<byte> t1 = Vector512.LoadUnsafe(ref lutRef, 64);
            Vector512<byte> t2 = Vector512.LoadUnsafe(ref lutRef, 128);
            Vector512<byte> t3 = Vector512.LoadUnsafe(ref lutRef, 192);
            Vector512<byte> rgbMask = Vector512.Create(0x00FFFFFFu).AsByte();
            Vector512<byte> aMask = Vector512.Create(0xFF000000u).AsByte();
            Vector512<sbyte> zero = Vector512<sbyte>.Zero;
            ref byte bytePtr = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(pixels));

            int simdEnd = len - 16;
            for (; i <= simdEnd; i += 16)
            {
                nuint byteOffset = (nuint)(i * 4);
                Vector512<byte> px = Vector512.LoadUnsafe(ref bytePtr, byteOffset);
                Vector512<byte> lo = Avx512Vbmi.PermuteVar64x8x2(t0, px, t1);
                Vector512<byte> hi = Avx512Vbmi.PermuteVar64x8x2(t2, px, t3);
                Vector512<byte> hiMask = Vector512.LessThan(px.AsSByte(), zero).AsByte();
                Vector512<byte> mapped = Vector512.ConditionalSelect(hiMask, hi, lo);
                ((mapped & rgbMask) | (px & aMask)).StoreUnsafe(ref bytePtr, byteOffset);
            }
        }
#endif

        int unrolledEnd = len - 4;
        for (; i <= unrolledEnd; i += 4)
        {
            uint p0 = Unsafe.Add(ref ptr, i);
            uint p1 = Unsafe.Add(ref ptr, i + 1);
            uint p2 = Unsafe.Add(ref ptr, i + 2);
            uint p3 = Unsafe.Add(ref ptr, i + 3);

            Unsafe.Add(ref ptr, i) =
                Unsafe.Add(ref lutRef, (nuint)(p0 & 0xFFu))
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p0 >> 8) & 0xFFu)) << 8)
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p0 >> 16) & 0xFFu)) << 16)
                | (p0 & 0xFF000000u);

            Unsafe.Add(ref ptr, i + 1) =
                Unsafe.Add(ref lutRef, (nuint)(p1 & 0xFFu))
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p1 >> 8) & 0xFFu)) << 8)
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p1 >> 16) & 0xFFu)) << 16)
                | (p1 & 0xFF000000u);

            Unsafe.Add(ref ptr, i + 2) =
                Unsafe.Add(ref lutRef, (nuint)(p2 & 0xFFu))
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p2 >> 8) & 0xFFu)) << 8)
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p2 >> 16) & 0xFFu)) << 16)
                | (p2 & 0xFF000000u);

            Unsafe.Add(ref ptr, i + 3) =
                Unsafe.Add(ref lutRef, (nuint)(p3 & 0xFFu))
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p3 >> 8) & 0xFFu)) << 8)
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p3 >> 16) & 0xFFu)) << 16)
                | (p3 & 0xFF000000u);
        }

        for (; i < len; i++)
        {
            uint p = Unsafe.Add(ref ptr, i);
            Unsafe.Add(ref ptr, i) =
                Unsafe.Add(ref lutRef, (nuint)(p & 0xFFu))
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p >> 8) & 0xFFu)) << 8)
                | ((uint)Unsafe.Add(ref lutRef, (nuint)((p >> 16) & 0xFFu)) << 16)
                | (p & 0xFF000000u);
        }
    }

    internal static void ApplyXorMask(Span<PixelData> slice, uint leMask)
    {
        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < slice.Length; k++)
            {
                PixelData p = slice[k];
                slice[k] = new PixelData((byte)(255 - p.R), (byte)(255 - p.G), (byte)(255 - p.B), p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(slice);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int len = data.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            var mask512 = Vector512.Create(leMask);
            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> v = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                (v ^ mask512).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && i <= len - Vector256<uint>.Count)
        {
            var mask256 = Vector256.Create(leMask);
            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> v = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                (v ^ mask256).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - Vector128<uint>.Count)
        {
            var mask128 = Vector128.Create(leMask);
            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> v = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                (v ^ mask128).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint p = ref Unsafe.Add(ref ptr, i);
            p ^= leMask;
        }
    }

    internal static void ApplyAndMask(Span<PixelData> slice, uint leMask)
    {
        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < slice.Length; k++)
            {
                PixelData p = slice[k];
                slice[k] = new PixelData(
                    (leMask & 0xFFu) != 0 ? p.R : (byte)0,
                    (leMask & 0xFF00u) != 0 ? p.G : (byte)0,
                    (leMask & 0xFF0000u) != 0 ? p.B : (byte)0,
                    p.A);
            }
            return;
        }

        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(slice);
        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int len = data.Length;
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            var mask512 = Vector512.Create(leMask);
            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> v = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                (v & mask512).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && i <= len - Vector256<uint>.Count)
        {
            var mask256 = Vector256.Create(leMask);
            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> v = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                (v & mask256).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - Vector128<uint>.Count)
        {
            var mask128 = Vector128.Create(leMask);
            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> v = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                (v & mask128).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint p = ref Unsafe.Add(ref ptr, i);
            p &= leMask;
        }
    }

    internal static void ShuffleChannels(Span<PixelData> slice, uint lePixelShufflePattern)
    {
        byte b0 = (byte)lePixelShufflePattern;
        byte b1 = (byte)(lePixelShufflePattern >> 8);
        byte b2 = (byte)(lePixelShufflePattern >> 16);

        if (!BitConverter.IsLittleEndian)
        {
            for (int k = 0; k < slice.Length; k++)
            {
                PixelData p = slice[k];
                byte c0 = b0 == 0 ? p.R : b0 == 1 ? p.G : p.B;
                byte c1 = b1 == 0 ? p.R : b1 == 1 ? p.G : p.B;
                byte c2 = b2 == 0 ? p.R : b2 == 1 ? p.G : p.B;
                slice[k] = new PixelData(c0, c1, c2, p.A);
            }
            return;
        }

        Span<byte> bytes = MemoryMarshal.AsBytes(slice);
        ref byte ptr = ref MemoryMarshal.GetReference(bytes);
        int byteLen = bytes.Length;
        int i = 0;

        Vector128<byte> mask128 = Vector128.Create(
            b0, b1, b2, (byte)3,
            (byte)(b0 + 4), (byte)(b1 + 4), (byte)(b2 + 4), (byte)7,
            (byte)(b0 + 8), (byte)(b1 + 8), (byte)(b2 + 8), (byte)11,
            (byte)(b0 + 12), (byte)(b1 + 12), (byte)(b2 + 12), (byte)15);

        if (Avx512BW.IsSupported && byteLen >= Vector512<byte>.Count)
        {
            Vector256<byte> mask256 = Vector256.Create(mask128, mask128);
            Vector512<byte> mask512 = Vector512.Create(mask256, mask256);
            int end = byteLen - Vector512<byte>.Count;
            for (; i <= end; i += Vector512<byte>.Count)
            {
                Vector512<byte> v = Vector512.LoadUnsafe(ref ptr, (nuint)i);
                Avx512BW.Shuffle(v, mask512).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Avx2.IsSupported && i <= byteLen - Vector256<byte>.Count)
        {
            Vector256<byte> mask256 = Vector256.Create(mask128, mask128);
            int end = byteLen - Vector256<byte>.Count;
            for (; i <= end; i += Vector256<byte>.Count)
            {
                Vector256<byte> v = Vector256.LoadUnsafe(ref ptr, (nuint)i);
                Avx2.Shuffle(v, mask256).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= byteLen - Vector128<byte>.Count)
        {
            int end = byteLen - Vector128<byte>.Count;
            for (; i <= end; i += Vector128<byte>.Count)
            {
                Vector128<byte> v = Vector128.LoadUnsafe(ref ptr, (nuint)i);
                Vector128.Shuffle(v, mask128).StoreUnsafe(ref ptr, (nuint)i);
            }
        }

        for (; i < byteLen; i += 4)
        {
            byte r = Unsafe.Add(ref ptr, i);
            byte g = Unsafe.Add(ref ptr, i + 1);
            byte b = Unsafe.Add(ref ptr, i + 2);
            Unsafe.Add(ref ptr, i) = b0 == 0 ? r : b0 == 1 ? g : b;
            Unsafe.Add(ref ptr, i + 1) = b1 == 0 ? r : b1 == 1 ? g : b;
            Unsafe.Add(ref ptr, i + 2) = b2 == 0 ? r : b2 == 1 ? g : b;
        }
    }

    internal static void ApplyFlipHorizontal(ImageBuffer buffer)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        if (width <= 1 || height <= 0)
            return;

        if (height == 1)
        {
            ApplyFlipBoth(buffer);
            return;
        }

        PixelData[] pixels = buffer.Pixels;
        int total = width * height;

        if (total < ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            for (int y = 0; y < height; y++)
                ReversePixels(pixels.AsSpan(y * width, width));
            return;
        }

        int bandCount = Math.Min(height, Environment.ProcessorCount);
        int rowsPerBand = height / bandCount;
        int remainder = height % bandCount;

        Parallel.For(0, bandCount, b =>
        {
            int yStart = b * rowsPerBand + Math.Min(b, remainder);
            int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
            for (int y = yStart; y < yEnd; y++)
                ReversePixels(pixels.AsSpan(y * width, width));
        });
    }

    internal static void ApplyFlipVertical(ImageBuffer buffer)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        if (width <= 0 || height <= 1)
            return;

        PixelData[] pixels = buffer.Pixels;
        int halfHeight = height / 2;
        int total = width * height;

        if (total < ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            for (int y = 0; y < halfHeight; y++)
                SwapDisjointSpans(pixels.AsSpan(y * width, width), pixels.AsSpan((height - 1 - y) * width, width));
            return;
        }

        if (halfHeight == 1)
        {
            int partitions = Math.Min(Environment.ProcessorCount, Math.Max(1, width / (ParallelPixelThreshold / 2)));
            if (partitions <= 1)
            {
                SwapDisjointSpans(pixels.AsSpan(0, width), pixels.AsSpan(width, width));
                return;
            }

            int chunkSize = ((width + partitions - 1) / partitions + (ChunkAlignment - 1)) & ~(ChunkAlignment - 1);
            int chunkCount = (width + chunkSize - 1) / chunkSize;
            Parallel.For(0, chunkCount, chunkIndex =>
            {
                int start = chunkIndex * chunkSize;
                int count = Math.Min(chunkSize, width - start);
                SwapDisjointSpans(pixels.AsSpan(start, count), pixels.AsSpan(width + start, count));
            });
            return;
        }

        int bandCount = Math.Min(halfHeight, Environment.ProcessorCount);
        int rowsPerBand = halfHeight / bandCount;
        int remainder = halfHeight % bandCount;

        Parallel.For(0, bandCount, b =>
        {
            int yStart = b * rowsPerBand + Math.Min(b, remainder);
            int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
            for (int y = yStart; y < yEnd; y++)
                SwapDisjointSpans(pixels.AsSpan(y * width, width), pixels.AsSpan((height - 1 - y) * width, width));
        });
    }

    internal static void ApplyFlipBoth(ImageBuffer buffer)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int total = width * height;
        if (total <= 1)
            return;

        PixelData[] pixels = buffer.Pixels;
        if (total < ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            ReversePixels(pixels.AsSpan(0, total));
            return;
        }

        int half = total / 2;
        int partitions = Math.Min(Environment.ProcessorCount, Math.Max(1, total / (ParallelPixelThreshold / 2)));
        if (partitions <= 1)
        {
            ReversePixels(pixels.AsSpan(0, total));
            return;
        }

        int chunkSize = ((half + partitions - 1) / partitions + (ChunkAlignment - 1)) & ~(ChunkAlignment - 1);
        int chunkCount = (half + chunkSize - 1) / chunkSize;

        Parallel.For(0, chunkCount, chunkIndex =>
        {
            int start = chunkIndex * chunkSize;
            int count = Math.Min(chunkSize, half - start);
            SwapAndReverseDisjoint(
                pixels.AsSpan(start, count),
                pixels.AsSpan(total - start - count, count));
        });
    }

    internal static void ReversePixels(Span<PixelData> pixels)
    {
        Span<uint> data = MemoryMarshal.Cast<PixelData, uint>(pixels);
        int len = data.Length;
        if (len <= 1)
            return;

        ref uint ptr = ref MemoryMarshal.GetReference(data);
        int left = 0;
        int right = len;

        if ((Avx512F.IsSupported || (Vector512.IsHardwareAccelerated && !Sse2.IsSupported)) && right - left >= 32)
        {
            Vector512<uint> rev512 = Vector512.Create(15u, 14u, 13u, 12u, 11u, 10u, 9u, 8u, 7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            while (right - left >= 32)
            {
                right -= 16;
                Vector512<uint> vL = Vector512.LoadUnsafe(ref ptr, (nuint)left);
                Vector512<uint> vR = Vector512.LoadUnsafe(ref ptr, (nuint)right);
                Vector512.Shuffle(vR, rev512).StoreUnsafe(ref ptr, (nuint)left);
                Vector512.Shuffle(vL, rev512).StoreUnsafe(ref ptr, (nuint)right);
                left += 16;
            }
        }

        if ((Avx2.IsSupported || (Vector256.IsHardwareAccelerated && !Sse2.IsSupported)) && right - left >= 16)
        {
            Vector256<uint> rev256 = Vector256.Create(7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            while (right - left >= 16)
            {
                right -= 8;
                Vector256<uint> vL = Vector256.LoadUnsafe(ref ptr, (nuint)left);
                Vector256<uint> vR = Vector256.LoadUnsafe(ref ptr, (nuint)right);
                Vector256.Shuffle(vR, rev256).StoreUnsafe(ref ptr, (nuint)left);
                Vector256.Shuffle(vL, rev256).StoreUnsafe(ref ptr, (nuint)right);
                left += 8;
            }
        }

        if (Sse2.IsSupported && right - left >= 8)
        {
            while (right - left >= 8)
            {
                right -= 4;
                Vector128<uint> vL = Vector128.LoadUnsafe(ref ptr, (nuint)left);
                Vector128<uint> vR = Vector128.LoadUnsafe(ref ptr, (nuint)right);
                Sse2.Shuffle(vR, 0x1B).StoreUnsafe(ref ptr, (nuint)left);
                Sse2.Shuffle(vL, 0x1B).StoreUnsafe(ref ptr, (nuint)right);
                left += 4;
            }
        }
        else if (Vector128.IsHardwareAccelerated && right - left >= 8)
        {
            Vector128<uint> rev128 = Vector128.Create(3u, 2u, 1u, 0u);
            while (right - left >= 8)
            {
                right -= 4;
                Vector128<uint> vL = Vector128.LoadUnsafe(ref ptr, (nuint)left);
                Vector128<uint> vR = Vector128.LoadUnsafe(ref ptr, (nuint)right);
                Vector128.Shuffle(vR, rev128).StoreUnsafe(ref ptr, (nuint)left);
                Vector128.Shuffle(vL, rev128).StoreUnsafe(ref ptr, (nuint)right);
                left += 4;
            }
        }

        right--;
        while (left < right)
        {
            ref uint a = ref Unsafe.Add(ref ptr, left);
            ref uint b = ref Unsafe.Add(ref ptr, right);
            (a, b) = (b, a);
            left++;
            right--;
        }
    }

    internal static void SwapAndReverseDisjoint(Span<PixelData> left, Span<PixelData> right)
    {
        Span<uint> lData = MemoryMarshal.Cast<PixelData, uint>(left);
        Span<uint> rData = MemoryMarshal.Cast<PixelData, uint>(right);
        int len = lData.Length;
        ref uint lPtr = ref MemoryMarshal.GetReference(lData);
        ref uint rPtr = ref MemoryMarshal.GetReference(rData);
        int i = 0;

        if ((Avx512F.IsSupported || (Vector512.IsHardwareAccelerated && !Sse2.IsSupported)) && len >= 16)
        {
            Vector512<uint> rev512 = Vector512.Create(15u, 14u, 13u, 12u, 11u, 10u, 9u, 8u, 7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            int end = len - 16;
            for (; i <= end; i += 16)
            {
                int rOff = len - i - 16;
                Vector512<uint> vL = Vector512.LoadUnsafe(ref lPtr, (nuint)i);
                Vector512<uint> vR = Vector512.LoadUnsafe(ref rPtr, (nuint)rOff);
                Vector512.Shuffle(vR, rev512).StoreUnsafe(ref lPtr, (nuint)i);
                Vector512.Shuffle(vL, rev512).StoreUnsafe(ref rPtr, (nuint)rOff);
            }
        }

        if ((Avx2.IsSupported || (Vector256.IsHardwareAccelerated && !Sse2.IsSupported)) && len - i >= 8)
        {
            Vector256<uint> rev256 = Vector256.Create(7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            int end = len - 8;
            for (; i <= end; i += 8)
            {
                int rOff = len - i - 8;
                Vector256<uint> vL = Vector256.LoadUnsafe(ref lPtr, (nuint)i);
                Vector256<uint> vR = Vector256.LoadUnsafe(ref rPtr, (nuint)rOff);
                Vector256.Shuffle(vR, rev256).StoreUnsafe(ref lPtr, (nuint)i);
                Vector256.Shuffle(vL, rev256).StoreUnsafe(ref rPtr, (nuint)rOff);
            }
        }

        if (Sse2.IsSupported && len - i >= 4)
        {
            int end = len - 4;
            for (; i <= end; i += 4)
            {
                int rOff = len - i - 4;
                Vector128<uint> vL = Vector128.LoadUnsafe(ref lPtr, (nuint)i);
                Vector128<uint> vR = Vector128.LoadUnsafe(ref rPtr, (nuint)rOff);
                Sse2.Shuffle(vR, 0x1B).StoreUnsafe(ref lPtr, (nuint)i);
                Sse2.Shuffle(vL, 0x1B).StoreUnsafe(ref rPtr, (nuint)rOff);
            }
        }
        else if (Vector128.IsHardwareAccelerated && len - i >= 4)
        {
            Vector128<uint> rev128 = Vector128.Create(3u, 2u, 1u, 0u);
            int end = len - 4;
            for (; i <= end; i += 4)
            {
                int rOff = len - i - 4;
                Vector128<uint> vL = Vector128.LoadUnsafe(ref lPtr, (nuint)i);
                Vector128<uint> vR = Vector128.LoadUnsafe(ref rPtr, (nuint)rOff);
                Vector128.Shuffle(vR, rev128).StoreUnsafe(ref lPtr, (nuint)i);
                Vector128.Shuffle(vL, rev128).StoreUnsafe(ref rPtr, (nuint)rOff);
            }
        }

        for (; i < len; i++)
        {
            ref uint a = ref Unsafe.Add(ref lPtr, i);
            ref uint b = ref Unsafe.Add(ref rPtr, len - 1 - i);
            (a, b) = (b, a);
        }
    }

    internal static void CopyReversed(ReadOnlySpan<PixelData> src, Span<PixelData> dst)
    {
        ReadOnlySpan<uint> sData = MemoryMarshal.Cast<PixelData, uint>(src);
        Span<uint> dData = MemoryMarshal.Cast<PixelData, uint>(dst);
        int len = sData.Length;
        ref uint sPtr = ref MemoryMarshal.GetReference(sData);
        ref uint dPtr = ref MemoryMarshal.GetReference(dData);
        int i = 0;

        if ((Avx512F.IsSupported || (Vector512.IsHardwareAccelerated && !Sse2.IsSupported)) && len >= 16)
        {
            Vector512<uint> rev512 = Vector512.Create(15u, 14u, 13u, 12u, 11u, 10u, 9u, 8u, 7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            int end = len - 16;
            for (; i <= end; i += 16)
            {
                Vector512<uint> v = Vector512.LoadUnsafe(ref sPtr, (nuint)i);
                Vector512.Shuffle(v, rev512).StoreUnsafe(ref dPtr, (nuint)(len - i - 16));
            }
        }

        if ((Avx2.IsSupported || (Vector256.IsHardwareAccelerated && !Sse2.IsSupported)) && len - i >= 8)
        {
            Vector256<uint> rev256 = Vector256.Create(7u, 6u, 5u, 4u, 3u, 2u, 1u, 0u);
            int end = len - 8;
            for (; i <= end; i += 8)
            {
                Vector256<uint> v = Vector256.LoadUnsafe(ref sPtr, (nuint)i);
                Vector256.Shuffle(v, rev256).StoreUnsafe(ref dPtr, (nuint)(len - i - 8));
            }
        }

        if (Sse2.IsSupported && len - i >= 4)
        {
            int end = len - 4;
            for (; i <= end; i += 4)
            {
                Vector128<uint> v = Vector128.LoadUnsafe(ref sPtr, (nuint)i);
                Sse2.Shuffle(v, 0x1B).StoreUnsafe(ref dPtr, (nuint)(len - i - 4));
            }
        }
        else if (Vector128.IsHardwareAccelerated && len - i >= 4)
        {
            Vector128<uint> rev128 = Vector128.Create(3u, 2u, 1u, 0u);
            int end = len - 4;
            for (; i <= end; i += 4)
            {
                Vector128<uint> v = Vector128.LoadUnsafe(ref sPtr, (nuint)i);
                Vector128.Shuffle(v, rev128).StoreUnsafe(ref dPtr, (nuint)(len - i - 4));
            }
        }

        for (; i < len; i++)
            Unsafe.Add(ref dPtr, len - 1 - i) = Unsafe.Add(ref sPtr, i);
    }

    internal static void SwapDisjointSpans(Span<PixelData> a, Span<PixelData> b)
    {
        Span<uint> aData = MemoryMarshal.Cast<PixelData, uint>(a);
        Span<uint> bData = MemoryMarshal.Cast<PixelData, uint>(b);
        int len = aData.Length;
        ref uint aPtr = ref MemoryMarshal.GetReference(aData);
        ref uint bPtr = ref MemoryMarshal.GetReference(bData);
        int i = 0;

        if (Vector512.IsHardwareAccelerated && len >= Vector512<uint>.Count)
        {
            int end = len - Vector512<uint>.Count;
            for (; i <= end; i += Vector512<uint>.Count)
            {
                Vector512<uint> va = Vector512.LoadUnsafe(ref aPtr, (nuint)i);
                Vector512<uint> vb = Vector512.LoadUnsafe(ref bPtr, (nuint)i);
                vb.StoreUnsafe(ref aPtr, (nuint)i);
                va.StoreUnsafe(ref bPtr, (nuint)i);
            }
        }

        if (Vector256.IsHardwareAccelerated && len - i >= Vector256<uint>.Count)
        {
            int end = len - Vector256<uint>.Count;
            for (; i <= end; i += Vector256<uint>.Count)
            {
                Vector256<uint> va = Vector256.LoadUnsafe(ref aPtr, (nuint)i);
                Vector256<uint> vb = Vector256.LoadUnsafe(ref bPtr, (nuint)i);
                vb.StoreUnsafe(ref aPtr, (nuint)i);
                va.StoreUnsafe(ref bPtr, (nuint)i);
            }
        }

        if (Vector128.IsHardwareAccelerated && len - i >= Vector128<uint>.Count)
        {
            int end = len - Vector128<uint>.Count;
            for (; i <= end; i += Vector128<uint>.Count)
            {
                Vector128<uint> va = Vector128.LoadUnsafe(ref aPtr, (nuint)i);
                Vector128<uint> vb = Vector128.LoadUnsafe(ref bPtr, (nuint)i);
                vb.StoreUnsafe(ref aPtr, (nuint)i);
                va.StoreUnsafe(ref bPtr, (nuint)i);
            }
        }

        for (; i < len; i++)
        {
            ref uint pa = ref Unsafe.Add(ref aPtr, i);
            ref uint pb = ref Unsafe.Add(ref bPtr, i);
            (pa, pb) = (pb, pa);
        }
    }
}
