using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PixelSimd.Filters;

/// <summary>
/// Applies deterministic additive white Gaussian noise (AWGN) in place while preserving alpha.
/// </summary>
public sealed class GaussianNoiseFilter : IFilter
{
    private const float InvSqrt2 = 0.7071067811865475f;
    private const float HalfPi = MathF.PI * 0.5f;
    private const float Ln2 = 0.6931471805599453f;
    private const float Inv2Pow24 = 1.0f / 16777216.0f;

    private double _sigma = 0.05;

    /// <summary>
    /// Gets or sets the normalized noise standard deviation, clamped to [0.0, 1.0] (NaN maps to 0.0).
    /// Scaled by 255.0 when applied to 8-bit RGB channels. Defaults to 0.05.
    /// </summary>
    public double Sigma
    {
        get => _sigma;
        set => _sigma = NormalizeSigma(value);
    }

    /// <summary>
    /// Gets or sets the deterministic PRNG seed. Defaults to 0.
    /// </summary>
    public int Seed { get; set; }

    /// <summary>
    /// Gets or sets whether identical noise is added across R, G, and B channels so grayscale images remain grayscale.
    /// Defaults to <see langword="false"/>.
    /// </summary>
    public bool Monochrome { get; set; }

    /// <summary>
    /// Initializes a new <see cref="GaussianNoiseFilter"/> with default parameters (Sigma = 0.05, Seed = 0, Monochrome = false).
    /// </summary>
    public GaussianNoiseFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="GaussianNoiseFilter"/> with the specified parameters.
    /// </summary>
    /// <param name="sigma">Normalized noise standard deviation in [0.0, 1.0].</param>
    /// <param name="seed">Deterministic PRNG seed. Defaults to 0.</param>
    /// <param name="monochrome">If <see langword="true"/>, adds identical noise to R, G, and B channels. Defaults to <see langword="false"/>.</param>
    public GaussianNoiseFilter(double sigma, int seed = 0, bool monochrome = false)
    {
        _sigma = NormalizeSigma(sigma);
        Seed = seed;
        Monochrome = monochrome;
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ApplyCore(buffer, allowParallel: true);
    }

    internal void ApplyCore(ImageBuffer buffer, bool allowParallel)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        PixelData[] pixels = buffer.Pixels;

        if (width <= 0 || height <= 0 || pixels.Length < width * height || _sigma == 0.0)
            return;

        float scaledSigma = (float)(_sigma * 255.0);
        int seed = Seed;
        bool monochrome = Monochrome;

        if (allowParallel &&
            width * height >= PixelOperations.ParallelPixelThreshold &&
            Environment.ProcessorCount > 1 &&
            height >= 4)
        {
            int bandCount = Math.Clamp(height / 4, 1, Environment.ProcessorCount);
            int rowsPerBand = height / bandCount;
            int remainder = height % bandCount;

            Parallel.For(0, bandCount, b =>
            {
                int yStart = b * rowsPerBand + Math.Min(b, remainder);
                int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
                for (int y = yStart; y < yEnd; y++)
                    ProcessRow(pixels.AsSpan(y * width, width), y, seed, scaledSigma, monochrome);
            });
        }
        else
        {
            for (int y = 0; y < height; y++)
                ProcessRow(pixels.AsSpan(y * width, width), y, seed, scaledSigma, monochrome);
        }
    }

    private static double NormalizeSigma(double value) =>
        double.IsNaN(value) ? 0.0 : Math.Clamp(value, 0.0, 1.0);

    private static void ProcessRow(Span<PixelData> row, int y, int seed, float scaledSigma, bool monochrome)
    {
        int width = row.Length;
        int x = 0;

        if (Avx512F.IsSupported && BitConverter.IsLittleEndian &&
            ((monochrome && width >= 32) || (!monochrome && width >= 8)))
        {
            x = ProcessRowAvx512(row, y, seed, scaledSigma, monochrome);
        }
        else if (Avx2.IsSupported && Fma.IsSupported && BitConverter.IsLittleEndian &&
                 ((monochrome && width >= 16) || (!monochrome && width >= 4)))
        {
            x = ProcessRowAvx2(row, y, seed, scaledSigma, monochrome);
        }

        if (x < width)
            ProcessRowScalarTail(row.Slice(x), x, y, seed, scaledSigma, monochrome);
    }

    [SkipLocalsInit]
    private static int ProcessRowAvx512(Span<PixelData> row, int y, int seed, float scaledSigma, bool monochrome)
    {
        Span<uint> seedBuf = stackalloc uint[64];
        ulong sm = (((ulong)(uint)seed << 32) | (uint)y) + 0x9E3779B97F4A7C15UL;
        for (int lane = 0; lane < 16; lane++)
        {
            ulong a = SplitMix64(ref sm);
            ulong b = SplitMix64(ref sm);
            if ((a | b) == 0)
                a = 1;
            seedBuf[lane] = (uint)a;
            seedBuf[16 + lane] = (uint)(a >> 32);
            seedBuf[32 + lane] = (uint)b;
            seedBuf[48 + lane] = (uint)(b >> 32);
        }

        ref uint sb = ref MemoryMarshal.GetReference(seedBuf);
        Vector512<uint> s0 = Vector512.LoadUnsafe(ref sb, 0);
        Vector512<uint> s1 = Vector512.LoadUnsafe(ref sb, 16);
        Vector512<uint> s2 = Vector512.LoadUnsafe(ref sb, 32);
        Vector512<uint> s3 = Vector512.LoadUnsafe(ref sb, 48);

        var vSigma = Vector512.Create(scaledSigma);
        var zero = Vector512<float>.Zero;
        var max255 = Vector512.Create(255.0f);
        var rgbMask = Vector128.Create(0x00FFFFFFu).AsByte();
        var aMask = Vector128.Create(0xFF000000u).AsByte();

        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(row));
        int width = row.Length;
        int x = 0;

        if (monochrome)
        {
            var shuf0 = Vector512.Create(0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3);
            var shuf1 = Vector512.Create(4, 4, 4, 4, 5, 5, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7);
            var shuf2 = Vector512.Create(8, 8, 8, 8, 9, 9, 9, 9, 10, 10, 10, 10, 11, 11, 11, 11);
            var shuf3 = Vector512.Create(12, 12, 12, 12, 13, 13, 13, 13, 14, 14, 14, 14, 15, 15, 15, 15);

            int simdEnd = width - 32;
            for (; x <= simdEnd; x += 32)
            {
                NextNormalPair512(ref s0, ref s1, ref s2, ref s3, vSigma, out Vector512<float> n0, out Vector512<float> n1);

                ApplyNoise4Px512(ref dstRef, x * 4, Vector512.Shuffle(n0, shuf0), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 4) * 4, Vector512.Shuffle(n0, shuf1), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 8) * 4, Vector512.Shuffle(n0, shuf2), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 12) * 4, Vector512.Shuffle(n0, shuf3), zero, max255, rgbMask, aMask);

                ApplyNoise4Px512(ref dstRef, (x + 16) * 4, Vector512.Shuffle(n1, shuf0), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 20) * 4, Vector512.Shuffle(n1, shuf1), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 24) * 4, Vector512.Shuffle(n1, shuf2), zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 28) * 4, Vector512.Shuffle(n1, shuf3), zero, max255, rgbMask, aMask);
            }
        }
        else
        {
            int simdEnd = width - 8;
            for (; x <= simdEnd; x += 8)
            {
                NextNormalPair512(ref s0, ref s1, ref s2, ref s3, vSigma, out Vector512<float> n0, out Vector512<float> n1);
                ApplyNoise4Px512(ref dstRef, x * 4, n0, zero, max255, rgbMask, aMask);
                ApplyNoise4Px512(ref dstRef, (x + 4) * 4, n1, zero, max255, rgbMask, aMask);
            }
        }

        return x;
    }

    [SkipLocalsInit]
    private static int ProcessRowAvx2(Span<PixelData> row, int y, int seed, float scaledSigma, bool monochrome)
    {
        Span<uint> seedBuf = stackalloc uint[32];
        ulong sm = (((ulong)(uint)seed << 32) | (uint)y) + 0x9E3779B97F4A7C15UL;
        for (int lane = 0; lane < 8; lane++)
        {
            ulong a = SplitMix64(ref sm);
            ulong b = SplitMix64(ref sm);
            if ((a | b) == 0)
                a = 1;
            seedBuf[lane] = (uint)a;
            seedBuf[8 + lane] = (uint)(a >> 32);
            seedBuf[16 + lane] = (uint)b;
            seedBuf[24 + lane] = (uint)(b >> 32);
        }

        ref uint sb = ref MemoryMarshal.GetReference(seedBuf);
        Vector256<uint> s0 = Vector256.LoadUnsafe(ref sb, 0);
        Vector256<uint> s1 = Vector256.LoadUnsafe(ref sb, 8);
        Vector256<uint> s2 = Vector256.LoadUnsafe(ref sb, 16);
        Vector256<uint> s3 = Vector256.LoadUnsafe(ref sb, 24);

        var vSigma = Vector256.Create(scaledSigma);
        var zero = Vector256<float>.Zero;
        var max255 = Vector256.Create(255.0f);

        ref byte dstRef = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(row));
        int width = row.Length;
        int x = 0;

        if (monochrome)
        {
            var shuf0 = Vector256.Create(0, 0, 0, 0, 1, 1, 1, 1);
            var shuf1 = Vector256.Create(2, 2, 2, 2, 3, 3, 3, 3);
            var shuf2 = Vector256.Create(4, 4, 4, 4, 5, 5, 5, 5);
            var shuf3 = Vector256.Create(6, 6, 6, 6, 7, 7, 7, 7);

            int simdEnd = width - 16;
            for (; x <= simdEnd; x += 16)
            {
                NextNormalPair256(ref s0, ref s1, ref s2, ref s3, vSigma, out Vector256<float> n0, out Vector256<float> n1);

                ApplyNoise2Px256(ref dstRef, x * 4, Vector256.Shuffle(n0, shuf0), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 2) * 4, Vector256.Shuffle(n0, shuf1), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 4) * 4, Vector256.Shuffle(n0, shuf2), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 6) * 4, Vector256.Shuffle(n0, shuf3), zero, max255);

                ApplyNoise2Px256(ref dstRef, (x + 8) * 4, Vector256.Shuffle(n1, shuf0), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 10) * 4, Vector256.Shuffle(n1, shuf1), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 12) * 4, Vector256.Shuffle(n1, shuf2), zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 14) * 4, Vector256.Shuffle(n1, shuf3), zero, max255);
            }
        }
        else
        {
            int simdEnd = width - 4;
            for (; x <= simdEnd; x += 4)
            {
                NextNormalPair256(ref s0, ref s1, ref s2, ref s3, vSigma, out Vector256<float> n0, out Vector256<float> n1);
                ApplyNoise2Px256(ref dstRef, x * 4, n0, zero, max255);
                ApplyNoise2Px256(ref dstRef, (x + 2) * 4, n1, zero, max255);
            }
        }

        return x;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyNoise4Px512(
        ref byte dstRef,
        int byteOffset,
        Vector512<float> noise,
        Vector512<float> zero,
        Vector512<float> max255,
        Vector128<byte> rgbMask,
        Vector128<byte> aMask)
    {
        Vector128<byte> orig = Vector128.LoadUnsafe(ref dstRef, (nuint)byteOffset);
        Vector512<float> px = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(orig));
        Vector512<float> clamped = Vector512.Min(Vector512.Max(px + noise, zero), max255);
        Vector512<uint> ints = Avx512F.ConvertToVector512Int32(clamped).AsUInt32();
        Vector256<ushort> u16 = Vector512.Narrow(ints, ints).GetLower();
        Vector128<byte> packed = Vector256.Narrow(u16, u16).GetLower();
        ((packed & rgbMask) | (orig & aMask)).StoreUnsafe(ref dstRef, (nuint)byteOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyNoise2Px256(
        ref byte dstRef,
        int byteOffset,
        Vector256<float> noise,
        Vector256<float> zero,
        Vector256<float> max255)
    {
        ulong orig2Px = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref dstRef, byteOffset));
        Vector256<float> px = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(orig2Px).AsByte()));
        Vector256<float> clamped = Vector256.Min(Vector256.Max(px + noise, zero), max255);
        Vector256<uint> ints = Avx.ConvertToVector256Int32(clamped).AsUInt32();
        Vector128<ushort> u16 = Vector256.Narrow(ints, ints).GetLower();
        Vector128<byte> bytes = Vector128.Narrow(u16, u16);

        ulong packed2Px = bytes.AsUInt64().GetElement(0);
        Unsafe.WriteUnaligned(
            ref Unsafe.Add(ref dstRef, byteOffset),
            (packed2Px & 0x00FFFFFF_00FFFFFFul) | (orig2Px & 0xFF000000_FF000000ul));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<uint> NextXoshiro512(
        ref Vector512<uint> s0,
        ref Vector512<uint> s1,
        ref Vector512<uint> s2,
        ref Vector512<uint> s3)
    {
        Vector512<uint> res = s0 + s3;
        Vector512<uint> t = s1 << 9;
        s2 ^= s0;
        s3 ^= s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = (s3 << 11) | (s3 >> 21);
        return res;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> NextXoshiro256(
        ref Vector256<uint> s0,
        ref Vector256<uint> s1,
        ref Vector256<uint> s2,
        ref Vector256<uint> s3)
    {
        Vector256<uint> res = s0 + s3;
        Vector256<uint> t = s1 << 9;
        s2 ^= s0;
        s3 ^= s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = (s3 << 11) | (s3 >> 21);
        return res;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NextNormalPair512(
        ref Vector512<uint> s0,
        ref Vector512<uint> s1,
        ref Vector512<uint> s2,
        ref Vector512<uint> s3,
        Vector512<float> vSigma,
        out Vector512<float> n0,
        out Vector512<float> n1)
    {
        Vector512<uint> r1 = NextXoshiro512(ref s0, ref s1, ref s2, ref s3);
        Vector512<uint> r2 = NextXoshiro512(ref s0, ref s1, ref s2, ref s3);

        Vector512<float> vInv24 = Vector512.Create(Inv2Pow24);
        Vector512<float> u1 = (Vector512.ConvertToSingle(r1 >> 8) + Vector512.Create(0.5f)) * vInv24;
        Vector512<float> u2 = Vector512.ConvertToSingle(r2 >> 8) * vInv24;

        Vector512<float> lnU1 = FastLog512(u1);
        Vector512<float> mag = Vector512.Sqrt(Vector512.Max(Vector512<float>.Zero, Vector512.Create(-2.0f) * lnU1)) * vSigma;
        FastSinCos512(u2, out Vector512<float> sin, out Vector512<float> cos);

        n0 = mag * cos;
        n1 = mag * sin;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NextNormalPair256(
        ref Vector256<uint> s0,
        ref Vector256<uint> s1,
        ref Vector256<uint> s2,
        ref Vector256<uint> s3,
        Vector256<float> vSigma,
        out Vector256<float> n0,
        out Vector256<float> n1)
    {
        Vector256<uint> r1 = NextXoshiro256(ref s0, ref s1, ref s2, ref s3);
        Vector256<uint> r2 = NextXoshiro256(ref s0, ref s1, ref s2, ref s3);

        Vector256<float> vInv24 = Vector256.Create(Inv2Pow24);
        Vector256<float> u1 = (Vector256.ConvertToSingle(r1 >> 8) + Vector256.Create(0.5f)) * vInv24;
        Vector256<float> u2 = Vector256.ConvertToSingle(r2 >> 8) * vInv24;

        Vector256<float> lnU1 = FastLog256(u1);
        Vector256<float> mag = Vector256.Sqrt(Vector256.Max(Vector256<float>.Zero, Vector256.Create(-2.0f) * lnU1)) * vSigma;
        FastSinCos256(u2, out Vector256<float> sin, out Vector256<float> cos);

        n0 = mag * cos;
        n1 = mag * sin;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<float> FastLog512(Vector512<float> x)
    {
        Vector512<int> bits = x.AsInt32() + Vector512.Create(0x3F800000 - 0x3F3504F3);
        Vector512<float> e = Vector512.ConvertToSingle((bits >> 23) - Vector512.Create(127));
        Vector512<float> m = ((bits & Vector512.Create(0x007FFFFF)) + Vector512.Create(0x3F3504F3)).AsSingle();
        Vector512<float> f = m - Vector512.Create(1.0f);

        Vector512<float> p = Avx512F.FusedMultiplyAdd(f, Vector512.Create(-0.125f), Vector512.Create(1.0f / 7.0f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(-1.0f / 6.0f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(0.2f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(-0.25f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(1.0f / 3.0f));
        p = Avx512F.FusedMultiplyAdd(f, p, Vector512.Create(-0.5f));
        Vector512<float> ln1p = Avx512F.FusedMultiplyAdd(f * f, p, f);
        return Avx512F.FusedMultiplyAdd(e, Vector512.Create(Ln2), ln1p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> FastLog256(Vector256<float> x)
    {
        Vector256<int> bits = x.AsInt32() + Vector256.Create(0x3F800000 - 0x3F3504F3);
        Vector256<float> e = Vector256.ConvertToSingle((bits >> 23) - Vector256.Create(127));
        Vector256<float> m = ((bits & Vector256.Create(0x007FFFFF)) + Vector256.Create(0x3F3504F3)).AsSingle();
        Vector256<float> f = m - Vector256.Create(1.0f);

        Vector256<float> p = Fma.MultiplyAdd(f, Vector256.Create(-0.125f), Vector256.Create(1.0f / 7.0f));
        p = Fma.MultiplyAdd(f, p, Vector256.Create(-1.0f / 6.0f));
        p = Fma.MultiplyAdd(f, p, Vector256.Create(0.2f));
        p = Fma.MultiplyAdd(f, p, Vector256.Create(-0.25f));
        p = Fma.MultiplyAdd(f, p, Vector256.Create(1.0f / 3.0f));
        p = Fma.MultiplyAdd(f, p, Vector256.Create(-0.5f));
        Vector256<float> ln1p = Fma.MultiplyAdd(f * f, p, f);
        return Fma.MultiplyAdd(e, Vector256.Create(Ln2), ln1p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FastSinCos512(Vector512<float> u2, out Vector512<float> sinOut, out Vector512<float> cosOut)
    {
        Vector512<float> t = u2 * Vector512.Create(4.0f);
        Vector512<int> q = Avx512F.ConvertToVector512Int32WithTruncation(t);
        Vector512<float> frac = t - Vector512.ConvertToSingle(q);
        Vector512<float> x = (frac - Vector512.Create(0.5f)) * Vector512.Create(HalfPi);
        Vector512<float> x2 = x * x;

        Vector512<float> s = Avx512F.FusedMultiplyAdd(x2, Vector512.Create(-1.0f / 5040.0f), Vector512.Create(1.0f / 120.0f));
        s = Avx512F.FusedMultiplyAdd(x2, s, Vector512.Create(-1.0f / 6.0f));
        s = Avx512F.FusedMultiplyAdd(x2 * s, x, x);

        Vector512<float> c = Avx512F.FusedMultiplyAdd(x2, Vector512.Create(-1.0f / 720.0f), Vector512.Create(1.0f / 24.0f));
        c = Avx512F.FusedMultiplyAdd(x2, c, Vector512.Create(-0.5f));
        c = Avx512F.FusedMultiplyAdd(x2, c, Vector512.Create(1.0f));

        Vector512<float> vInvSqrt2 = Vector512.Create(InvSqrt2);
        Vector512<float> s0 = (s + c) * vInvSqrt2;
        Vector512<float> c0 = (c - s) * vInvSqrt2;

        Vector512<int> swapMask = Vector512.Equals(q & Vector512<int>.One, Vector512<int>.One);
        Vector512<float> sAbs = Vector512.ConditionalSelect(swapMask.AsSingle(), c0, s0);
        Vector512<float> cAbs = Vector512.ConditionalSelect(swapMask.AsSingle(), s0, c0);

        Vector512<uint> signBit = Vector512.Create(0x80000000u);
        Vector512<uint> sinSign = Vector512.Equals(q & Vector512.Create(2), Vector512.Create(2)).AsUInt32() & signBit;
        Vector512<uint> cosSign = Vector512.Equals((q + Vector512<int>.One) & Vector512.Create(2), Vector512.Create(2)).AsUInt32() & signBit;

        sinOut = (sAbs.AsUInt32() ^ sinSign).AsSingle();
        cosOut = (cAbs.AsUInt32() ^ cosSign).AsSingle();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FastSinCos256(Vector256<float> u2, out Vector256<float> sinOut, out Vector256<float> cosOut)
    {
        Vector256<float> t = u2 * Vector256.Create(4.0f);
        Vector256<int> q = Avx.ConvertToVector256Int32WithTruncation(t);
        Vector256<float> frac = t - Vector256.ConvertToSingle(q);
        Vector256<float> x = (frac - Vector256.Create(0.5f)) * Vector256.Create(HalfPi);
        Vector256<float> x2 = x * x;

        Vector256<float> s = Fma.MultiplyAdd(x2, Vector256.Create(-1.0f / 5040.0f), Vector256.Create(1.0f / 120.0f));
        s = Fma.MultiplyAdd(x2, s, Vector256.Create(-1.0f / 6.0f));
        s = Fma.MultiplyAdd(x2 * s, x, x);

        Vector256<float> c = Fma.MultiplyAdd(x2, Vector256.Create(-1.0f / 720.0f), Vector256.Create(1.0f / 24.0f));
        c = Fma.MultiplyAdd(x2, c, Vector256.Create(-0.5f));
        c = Fma.MultiplyAdd(x2, c, Vector256.Create(1.0f));

        Vector256<float> vInvSqrt2 = Vector256.Create(InvSqrt2);
        Vector256<float> s0 = (s + c) * vInvSqrt2;
        Vector256<float> c0 = (c - s) * vInvSqrt2;

        Vector256<int> swapMask = Vector256.Equals(q & Vector256<int>.One, Vector256<int>.One);
        Vector256<float> sAbs = Vector256.ConditionalSelect(swapMask.AsSingle(), c0, s0);
        Vector256<float> cAbs = Vector256.ConditionalSelect(swapMask.AsSingle(), s0, c0);

        Vector256<uint> signBit = Vector256.Create(0x80000000u);
        Vector256<uint> sinSign = Vector256.Equals(q & Vector256.Create(2), Vector256.Create(2)).AsUInt32() & signBit;
        Vector256<uint> cosSign = Vector256.Equals((q + Vector256<int>.One) & Vector256.Create(2), Vector256.Create(2)).AsUInt32() & signBit;

        sinOut = (sAbs.AsUInt32() ^ sinSign).AsSingle();
        cosOut = (cAbs.AsUInt32() ^ cosSign).AsSingle();
    }

    private static void ProcessRowScalarTail(Span<PixelData> row, int startX, int y, int seed, float scaledSigma, bool monochrome)
    {
        ulong sm = (((ulong)(uint)seed << 32) | (((ulong)(uint)y << 16) ^ (uint)startX)) + 0x9E3779B97F4A7C15UL;
        ulong s0 = SplitMix64(ref sm);
        ulong s1 = SplitMix64(ref sm);
        if ((s0 | s1) == 0)
            s0 = 1;

        int width = row.Length;
        int x = 0;

        if (monochrome)
        {
            for (; x <= width - 2; x += 2)
            {
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float n0, out float n1);

                PixelData p0 = row[x];
                row[x] = new PixelData(
                    AddAndClamp(p0.R, n0),
                    AddAndClamp(p0.G, n0),
                    AddAndClamp(p0.B, n0),
                    p0.A);

                PixelData p1 = row[x + 1];
                row[x + 1] = new PixelData(
                    AddAndClamp(p1.R, n1),
                    AddAndClamp(p1.G, n1),
                    AddAndClamp(p1.B, n1),
                    p1.A);
            }

            if (x < width)
            {
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float n0, out _);
                PixelData p = row[x];
                row[x] = new PixelData(
                    AddAndClamp(p.R, n0),
                    AddAndClamp(p.G, n0),
                    AddAndClamp(p.B, n0),
                    p.A);
            }
        }
        else
        {
            for (; x <= width - 2; x += 2)
            {
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float r0, out float g0);
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float b0, out float r1);
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float g1, out float b1);

                PixelData p0 = row[x];
                row[x] = new PixelData(
                    AddAndClamp(p0.R, r0),
                    AddAndClamp(p0.G, g0),
                    AddAndClamp(p0.B, b0),
                    p0.A);

                PixelData p1 = row[x + 1];
                row[x + 1] = new PixelData(
                    AddAndClamp(p1.R, r1),
                    AddAndClamp(p1.G, g1),
                    AddAndClamp(p1.B, b1),
                    p1.A);
            }

            if (x < width)
            {
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float r0, out float g0);
                NextNormalPairScalar(ref s0, ref s1, scaledSigma, out float b0, out _);
                PixelData p = row[x];
                row[x] = new PixelData(
                    AddAndClamp(p.R, r0),
                    AddAndClamp(p.G, g0),
                    AddAndClamp(p.B, b0),
                    p.A);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NextNormalPairScalar(ref ulong s0, ref ulong s1, float scaledSigma, out float n0, out float n1)
    {
        ulong r = BitOperations.RotateLeft(s0 + s1, 17) + s0;
        ulong t = s1 ^ s0;
        s0 = BitOperations.RotateLeft(s0, 49) ^ t ^ (t << 21);
        s1 = BitOperations.RotateLeft(t, 28);

        float u1 = (((uint)r >> 8) + 0.5f) * Inv2Pow24;
        float angle = ((uint)(r >> 40)) * (MathF.Tau * Inv2Pow24);

        float mag = MathF.Sqrt(-2.0f * MathF.Log(u1)) * scaledSigma;
        (float sin, float cos) = MathF.SinCos(angle);
        n0 = mag * cos;
        n1 = mag * sin;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong SplitMix64(ref ulong state)
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte AddAndClamp(byte channel, float noise)
    {
        int value = (int)MathF.Round(channel + noise);
        return (byte)Math.Clamp(value, 0, 255);
    }
}
