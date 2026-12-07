using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using PixelSimd.Filters;

namespace PixelSimd;

/// <summary>
/// Provides SIMD-accelerated geometric image transformations including orthogonal flips/rotations/transposes,
/// arbitrary-angle rotation, shear/skew, and general 2D affine transforms.
/// </summary>
public static class ImageTransformer
{
    private const int TileSize = 16;
    private const double AngleTolerance = 1e-9;
    private const double SlopeEpsilon = 1e-12;

    /// <summary>
    /// Returns a new <see cref="ImageBuffer"/> mirrored according to <paramref name="mode"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="mode">The axis or axes along which to mirror the image.</param>
    /// <returns>A newly allocated flipped <see cref="ImageBuffer"/>, or <paramref name="source"/> if it has zero width or height.</returns>
    public static ImageBuffer Flip(ImageBuffer source, FlipMode mode)
    {
        ArgumentNullException.ThrowIfNull(source);
        FlipFilter.ValidateFlipMode(mode);

        if (source.Width == 0 || source.Height == 0)
            return source;

        return mode switch
        {
            FlipMode.Horizontal => FlipHorizontalOutOfPlace(source),
            FlipMode.Vertical => FlipVerticalOutOfPlace(source),
            FlipMode.Both => FlipBothOutOfPlace(source),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported flip mode.")
        };
    }

    /// <summary>
    /// Rotates <paramref name="source"/> 90 degrees clockwise.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Rotate90(ImageBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Width == 0 || source.Height == 0)
            return source;

        return TransposeCore(source, reverseInRow: true, reverseDstRowOrder: false);
    }

    /// <summary>
    /// Rotates <paramref name="source"/> 180 degrees.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/> of the same dimensions, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Rotate180(ImageBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Width == 0 || source.Height == 0)
            return source;

        return FlipBothOutOfPlace(source);
    }

    /// <summary>
    /// Rotates <paramref name="source"/> 270 degrees clockwise (90 degrees counter-clockwise).
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Rotate270(ImageBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Width == 0 || source.Height == 0)
            return source;

        return TransposeCore(source, reverseInRow: false, reverseDstRowOrder: true);
    }

    /// <summary>
    /// Transposes <paramref name="source"/> across its main diagonal, mapping <c>(x, y)</c> to <c>(y, x)</c>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Transpose(ImageBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Width == 0 || source.Height == 0)
            return source;

        return TransposeCore(source, reverseInRow: false, reverseDstRowOrder: false);
    }

    /// <summary>
    /// Transposes <paramref name="source"/> across its anti-diagonal, mapping <c>(x, y)</c> to <c>(Height - 1 - y, Width - 1 - x)</c>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer AntiTranspose(ImageBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Width == 0 || source.Height == 0)
            return source;

        return TransposeCore(source, reverseInRow: true, reverseDstRowOrder: true);
    }

    /// <summary>
    /// Rotates <paramref name="source"/> clockwise by <paramref name="angleDegrees"/> around its center.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="angleDegrees">Clockwise rotation angle in degrees.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="expand">
    /// If <see langword="true"/>, expands output dimensions to bound the rotated image; if <see langword="false"/>, preserves source dimensions.
    /// Defaults to <see langword="true"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the rotated source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated rotated <see cref="ImageBuffer"/>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Rotate(
        ImageBuffer source,
        double angleDegrees,
        ResizeMode mode = ResizeMode.Bilinear,
        bool expand = true,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(angleDegrees))
            throw new ArgumentOutOfRangeException(nameof(angleDegrees), angleDegrees, "Rotation angle must be finite.");
        ImageResizer.ValidateResizeMode(mode);

        if (source.Width == 0 || source.Height == 0)
            return source;

        double normalized = angleDegrees % 360.0;
        if (normalized < 0.0)
            normalized += 360.0;
        if (Math.Abs(normalized - 360.0) < AngleTolerance)
            normalized = 0.0;

        if (Math.Abs(normalized) < AngleTolerance)
            return source.Clone();
        if (Math.Abs(normalized - 180.0) < AngleTolerance)
            return Rotate180(source);

        bool is90 = Math.Abs(normalized - 90.0) < AngleTolerance;
        bool is270 = Math.Abs(normalized - 270.0) < AngleTolerance;

        if (is90 && (expand || source.Width == source.Height))
            return Rotate90(source);
        if (is270 && (expand || source.Width == source.Height))
            return Rotate270(source);

        double sin, cos;
        if (is90)
        {
            sin = 1.0;
            cos = 0.0;
        }
        else if (is270)
        {
            sin = -1.0;
            cos = 0.0;
        }
        else
        {
            (sin, cos) = Math.SinCos(normalized * (Math.PI / 180.0));
        }

        int srcW = source.Width;
        int srcH = source.Height;
        int dstW = expand ? Math.Max(1, (int)Math.Ceiling(Math.Abs(srcW * cos) + Math.Abs(srcH * sin))) : srcW;
        int dstH = expand ? Math.Max(1, (int)Math.Ceiling(Math.Abs(srcW * sin) + Math.Abs(srcH * cos))) : srcH;

        double cxIn = (srcW - 1) * 0.5;
        double cyIn = (srcH - 1) * 0.5;
        double cxOut = (dstW - 1) * 0.5;
        double cyOut = (dstH - 1) * 0.5;

        double invM11 = cos;
        double invM12 = -sin;
        double invM21 = sin;
        double invM22 = cos;
        double invM31 = cxIn - cxOut * cos - cyOut * sin;
        double invM32 = cyIn + cxOut * sin - cyOut * cos;

        return ResampleAffineCore(source, dstW, dstH, invM11, invM12, invM21, invM22, invM31, invM32, mode, background);
    }

    /// <summary>
    /// Shears <paramref name="source"/> around its center by <paramref name="angleXDegrees"/> horizontally and <paramref name="angleYDegrees"/> vertically.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="angleXDegrees">Horizontal shear angle in degrees, strictly within <c>(-89, 89)</c>.</param>
    /// <param name="angleYDegrees">Vertical shear angle in degrees, strictly within <c>(-89, 89)</c>. Defaults to <c>0.0</c>.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="expand">
    /// If <see langword="true"/>, expands output dimensions to bound the sheared image corners; if <see langword="false"/>, preserves source dimensions.
    /// Defaults to <see langword="true"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the sheared source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated sheared <see cref="ImageBuffer"/>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer Shear(
        ImageBuffer source,
        double angleXDegrees,
        double angleYDegrees = 0.0,
        ResizeMode mode = ResizeMode.Bilinear,
        bool expand = true,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(angleXDegrees) || angleXDegrees <= -89.0 || angleXDegrees >= 89.0)
            throw new ArgumentOutOfRangeException(nameof(angleXDegrees), angleXDegrees, "Horizontal shear angle must be finite and strictly within (-89, 89) degrees.");
        if (!double.IsFinite(angleYDegrees) || angleYDegrees <= -89.0 || angleYDegrees >= 89.0)
            throw new ArgumentOutOfRangeException(nameof(angleYDegrees), angleYDegrees, "Vertical shear angle must be finite and strictly within (-89, 89) degrees.");
        ImageResizer.ValidateResizeMode(mode);

        double kx = Math.Tan(angleXDegrees * (Math.PI / 180.0));
        double ky = Math.Tan(angleYDegrees * (Math.PI / 180.0));
        double det = 1.0 - kx * ky;
        if (Math.Abs(det) < SlopeEpsilon)
            throw new ArgumentException("Combined shear angles produce a singular (non-invertible) transformation.", nameof(angleYDegrees));

        if (source.Width == 0 || source.Height == 0)
            return source;

        if (Math.Abs(kx) < SlopeEpsilon && Math.Abs(ky) < SlopeEpsilon)
            return source.Clone();

        int srcW = source.Width;
        int srcH = source.Height;
        int dstW = expand ? Math.Max(1, (int)Math.Ceiling(srcW + Math.Abs(kx) * srcH)) : srcW;
        int dstH = expand ? Math.Max(1, (int)Math.Ceiling(srcH + Math.Abs(ky) * srcW)) : srcH;

        double cxIn = (srcW - 1) * 0.5;
        double cyIn = (srcH - 1) * 0.5;
        double cxOut = (dstW - 1) * 0.5;
        double cyOut = (dstH - 1) * 0.5;

        double invDet = 1.0 / det;
        double invM11 = invDet;
        double invM12 = -ky * invDet;
        double invM21 = -kx * invDet;
        double invM22 = invDet;
        double invM31 = cxIn - invDet * (cxOut - kx * cyOut);
        double invM32 = cyIn - invDet * (-ky * cxOut + cyOut);

        return ResampleAffineCore(source, dstW, dstH, invM11, invM12, invM21, invM22, invM31, invM32, mode, background);
    }

    /// <summary>
    /// Applies a general forward 2D affine transformation <c>dst = src * matrix</c> to <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The source image buffer.</param>
    /// <param name="matrix">The forward 3x2 row-vector affine matrix.</param>
    /// <param name="outputWidth">Optional destination width in pixels (must be at least 1 if specified). Defaults to <c>source.Width</c>.</param>
    /// <param name="outputHeight">Optional destination height in pixels (must be at least 1 if specified). Defaults to <c>source.Height</c>.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the transformed source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated transformed <see cref="ImageBuffer"/>, or <paramref name="source"/> if empty.</returns>
    public static ImageBuffer TransformAffine(
        ImageBuffer source,
        Matrix3x2 matrix,
        int? outputWidth = null,
        int? outputHeight = null,
        ResizeMode mode = ResizeMode.Bilinear,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsFiniteMatrix(matrix))
            throw new ArgumentException("Affine matrix must contain only finite elements.", nameof(matrix));
        if (outputWidth.HasValue)
            ArgumentOutOfRangeException.ThrowIfLessThan(outputWidth.Value, 1, nameof(outputWidth));
        if (outputHeight.HasValue)
            ArgumentOutOfRangeException.ThrowIfLessThan(outputHeight.Value, 1, nameof(outputHeight));
        ImageResizer.ValidateResizeMode(mode);

        if (!Matrix3x2.Invert(matrix, out Matrix3x2 inv) || !IsFiniteMatrix(inv))
            throw new ArgumentException("Affine matrix is singular and cannot be inverted.", nameof(matrix));

        if (source.Width == 0 || source.Height == 0)
            return source;

        int dstW = outputWidth ?? source.Width;
        int dstH = outputHeight ?? source.Height;

        return ResampleAffineCore(source, dstW, dstH, inv.M11, inv.M12, inv.M21, inv.M22, inv.M31, inv.M32, mode, background);
    }

    private static bool IsFiniteMatrix(in Matrix3x2 m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) &&
        float.IsFinite(m.M21) && float.IsFinite(m.M22) &&
        float.IsFinite(m.M31) && float.IsFinite(m.M32);

    private static ImageBuffer FlipHorizontalOutOfPlace(ImageBuffer source)
    {
        int width = source.Width;
        int height = source.Height;
        ImageBuffer destination = ImageBuffer.CreateUninitialized(width, height);

        if (height == 1)
            return FlipBothOutOfPlace(source, destination);

        PixelData[] srcPixels = source.Pixels;
        PixelData[] dstPixels = destination.Pixels;
        int total = width * height;

        if (total < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                PixelOperations.CopyReversed(srcPixels.AsSpan(rowOffset, width), dstPixels.AsSpan(rowOffset, width));
            }
            return destination;
        }

        int bandCount = Math.Min(height, Environment.ProcessorCount);
        int rowsPerBand = height / bandCount;
        int remainder = height % bandCount;

        Parallel.For(0, bandCount, b =>
        {
            int yStart = b * rowsPerBand + Math.Min(b, remainder);
            int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
            for (int y = yStart; y < yEnd; y++)
            {
                int rowOffset = y * width;
                PixelOperations.CopyReversed(srcPixels.AsSpan(rowOffset, width), dstPixels.AsSpan(rowOffset, width));
            }
        });

        return destination;
    }

    private static ImageBuffer FlipVerticalOutOfPlace(ImageBuffer source)
    {
        int width = source.Width;
        int height = source.Height;
        ImageBuffer destination = ImageBuffer.CreateUninitialized(width, height);
        PixelData[] srcPixels = source.Pixels;
        PixelData[] dstPixels = destination.Pixels;
        int total = width * height;

        if (total < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1 || height < 2)
        {
            for (int y = 0; y < height; y++)
                srcPixels.AsSpan(y * width, width).CopyTo(dstPixels.AsSpan((height - 1 - y) * width, width));
            return destination;
        }

        int bandCount = Math.Min(height, Environment.ProcessorCount);
        int rowsPerBand = height / bandCount;
        int remainder = height % bandCount;

        Parallel.For(0, bandCount, b =>
        {
            int yStart = b * rowsPerBand + Math.Min(b, remainder);
            int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
            for (int y = yStart; y < yEnd; y++)
                srcPixels.AsSpan(y * width, width).CopyTo(dstPixels.AsSpan((height - 1 - y) * width, width));
        });

        return destination;
    }

    private static ImageBuffer FlipBothOutOfPlace(ImageBuffer source, ImageBuffer? existingDestination = null)
    {
        int width = source.Width;
        int height = source.Height;
        int total = width * height;
        ImageBuffer destination = existingDestination ?? ImageBuffer.CreateUninitialized(width, height);
        PixelData[] srcPixels = source.Pixels;
        PixelData[] dstPixels = destination.Pixels;

        if (total < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            PixelOperations.CopyReversed(srcPixels.AsSpan(0, total), dstPixels.AsSpan(0, total));
            return destination;
        }

        const int chunkAlignment = 16;
        int partitions = Math.Min(Environment.ProcessorCount, Math.Max(1, total / (PixelOperations.ParallelPixelThreshold / 2)));
        if (partitions <= 1)
        {
            PixelOperations.CopyReversed(srcPixels.AsSpan(0, total), dstPixels.AsSpan(0, total));
            return destination;
        }

        int chunkSize = ((total + partitions - 1) / partitions + (chunkAlignment - 1)) & ~(chunkAlignment - 1);
        int chunkCount = (total + chunkSize - 1) / chunkSize;

        Parallel.For(0, chunkCount, chunkIndex =>
        {
            int start = chunkIndex * chunkSize;
            int count = Math.Min(chunkSize, total - start);
            PixelOperations.CopyReversed(
                srcPixels.AsSpan(start, count),
                dstPixels.AsSpan(total - start - count, count));
        });

        return destination;
    }

    private static ImageBuffer TransposeCore(ImageBuffer source, bool reverseInRow, bool reverseDstRowOrder)
    {
        int srcW = source.Width;
        int srcH = source.Height;
        int dstW = srcH;
        int dstH = srcW;
        ImageBuffer destination = ImageBuffer.CreateUninitialized(dstW, dstH);

        PixelData[] srcPixels = source.Pixels;
        PixelData[] dstPixels = destination.Pixels;
        int total = srcW * srcH;

        int tileRows = (srcH + TileSize - 1) / TileSize;
        int tileCols = (srcW + TileSize - 1) / TileSize;

        if (total < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1 || (tileRows <= 1 && tileCols <= 1))
        {
            ProcessTileRowBand(srcPixels, srcW, srcH, dstPixels, dstW, dstH, 0, tileRows, reverseInRow, reverseDstRowOrder);
            return destination;
        }

        if (tileRows > 1)
        {
            int bandCount = Math.Min(tileRows, Environment.ProcessorCount);
            int rowsPerBand = tileRows / bandCount;
            int remainder = tileRows % bandCount;

            Parallel.For(0, bandCount, b =>
            {
                int trStart = b * rowsPerBand + Math.Min(b, remainder);
                int trEnd = trStart + rowsPerBand + (b < remainder ? 1 : 0);
                ProcessTileRowBand(srcPixels, srcW, srcH, dstPixels, dstW, dstH, trStart, trEnd, reverseInRow, reverseDstRowOrder);
            });
        }
        else
        {
            int bandCount = Math.Min(tileCols, Environment.ProcessorCount);
            int colsPerBand = tileCols / bandCount;
            int remainder = tileCols % bandCount;

            Parallel.For(0, bandCount, b =>
            {
                int tcStart = b * colsPerBand + Math.Min(b, remainder);
                int tcEnd = tcStart + colsPerBand + (b < remainder ? 1 : 0);
                ProcessTileColBand(srcPixels, srcW, srcH, dstPixels, dstW, dstH, tcStart, tcEnd, reverseInRow, reverseDstRowOrder);
            });
        }

        return destination;
    }

    private static void ProcessTileRowBand(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        PixelData[] dstPixels,
        int dstW,
        int dstH,
        int tileRowStart,
        int tileRowEnd,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        ref uint srcRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetArrayDataReference(srcPixels));
        ref uint dstRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetArrayDataReference(dstPixels));

        for (int ty = tileRowStart; ty < tileRowEnd; ty++)
        {
            int y0 = ty * TileSize;
            int yEnd = Math.Min(y0 + TileSize, srcH);

            for (int x0 = 0; x0 < srcW; x0 += TileSize)
            {
                int xEnd = Math.Min(x0 + TileSize, srcW);
                ProcessTile(ref srcRef, srcW, ref dstRef, dstW, dstH, x0, xEnd, y0, yEnd, reverseInRow, reverseDstRowOrder);
            }
        }
    }

    private static void ProcessTileColBand(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        PixelData[] dstPixels,
        int dstW,
        int dstH,
        int tileColStart,
        int tileColEnd,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        ref uint srcRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetArrayDataReference(srcPixels));
        ref uint dstRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetArrayDataReference(dstPixels));

        for (int tc = tileColStart; tc < tileColEnd; tc++)
        {
            int x0 = tc * TileSize;
            int xEnd = Math.Min(x0 + TileSize, srcW);
            ProcessTile(ref srcRef, srcW, ref dstRef, dstW, dstH, x0, xEnd, 0, srcH, reverseInRow, reverseDstRowOrder);
        }
    }

    private static void ProcessTile(
        ref uint srcRef,
        int srcW,
        ref uint dstRef,
        int dstW,
        int dstH,
        int x0,
        int xEnd,
        int y0,
        int yEnd,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        int y = y0;

        if (Avx2.IsSupported)
        {
            for (; y <= yEnd - 8; y += 8)
            {
                int x = x0;
                for (; x <= xEnd - 8; x += 8)
                    Transpose8x8Avx2(ref srcRef, srcW, ref dstRef, dstW, dstH, x, y, reverseInRow, reverseDstRowOrder);

                for (int sy = y; sy < y + 8; sy++)
                {
                    for (int sx = x; sx < xEnd; sx++)
                        TransposeScalarPixel(ref srcRef, srcW, ref dstRef, dstW, dstH, sx, sy, reverseInRow, reverseDstRowOrder);
                }
            }
        }

        if (Sse2.IsSupported)
        {
            for (; y <= yEnd - 4; y += 4)
            {
                int x = x0;
                for (; x <= xEnd - 4; x += 4)
                    Transpose4x4Sse2(ref srcRef, srcW, ref dstRef, dstW, dstH, x, y, reverseInRow, reverseDstRowOrder);

                for (int sy = y; sy < y + 4; sy++)
                {
                    for (int sx = x; sx < xEnd; sx++)
                        TransposeScalarPixel(ref srcRef, srcW, ref dstRef, dstW, dstH, sx, sy, reverseInRow, reverseDstRowOrder);
                }
            }
        }

        for (; y < yEnd; y++)
        {
            for (int x = x0; x < xEnd; x++)
                TransposeScalarPixel(ref srcRef, srcW, ref dstRef, dstW, dstH, x, y, reverseInRow, reverseDstRowOrder);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void TransposeScalarPixel(
        ref uint srcRef,
        int srcW,
        ref uint dstRef,
        int dstW,
        int dstH,
        int sx,
        int sy,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        int dx = reverseInRow ? (dstW - 1 - sy) : sy;
        int dy = reverseDstRowOrder ? (dstH - 1 - sx) : sx;
        Unsafe.Add(ref dstRef, dy * dstW + dx) = Unsafe.Add(ref srcRef, sy * srcW + sx);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose8x8Avx2(
        ref uint srcRef,
        int srcW,
        ref uint dstRef,
        int dstW,
        int dstH,
        int x,
        int y,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        Vector256<uint> r0, r1, r2, r3, r4, r5, r6, r7;
        int dstCol;

        if (!reverseInRow)
        {
            r0 = Vector256.LoadUnsafe(ref srcRef, (nuint)(y * srcW + x));
            r1 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 1) * srcW + x));
            r2 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 2) * srcW + x));
            r3 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 3) * srcW + x));
            r4 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 4) * srcW + x));
            r5 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 5) * srcW + x));
            r6 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 6) * srcW + x));
            r7 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 7) * srcW + x));
            dstCol = y;
        }
        else
        {
            r0 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 7) * srcW + x));
            r1 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 6) * srcW + x));
            r2 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 5) * srcW + x));
            r3 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 4) * srcW + x));
            r4 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 3) * srcW + x));
            r5 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 2) * srcW + x));
            r6 = Vector256.LoadUnsafe(ref srcRef, (nuint)((y + 1) * srcW + x));
            r7 = Vector256.LoadUnsafe(ref srcRef, (nuint)(y * srcW + x));
            dstCol = dstW - y - 8;
        }

        Vector256<uint> t0 = Avx2.UnpackLow(r0, r1);
        Vector256<uint> t1 = Avx2.UnpackHigh(r0, r1);
        Vector256<uint> t2 = Avx2.UnpackLow(r2, r3);
        Vector256<uint> t3 = Avx2.UnpackHigh(r2, r3);
        Vector256<uint> t4 = Avx2.UnpackLow(r4, r5);
        Vector256<uint> t5 = Avx2.UnpackHigh(r4, r5);
        Vector256<uint> t6 = Avx2.UnpackLow(r6, r7);
        Vector256<uint> t7 = Avx2.UnpackHigh(r6, r7);

        Vector256<uint> u0 = Avx2.UnpackLow(t0.AsUInt64(), t2.AsUInt64()).AsUInt32();
        Vector256<uint> u1 = Avx2.UnpackHigh(t0.AsUInt64(), t2.AsUInt64()).AsUInt32();
        Vector256<uint> u2 = Avx2.UnpackLow(t1.AsUInt64(), t3.AsUInt64()).AsUInt32();
        Vector256<uint> u3 = Avx2.UnpackHigh(t1.AsUInt64(), t3.AsUInt64()).AsUInt32();
        Vector256<uint> u4 = Avx2.UnpackLow(t4.AsUInt64(), t6.AsUInt64()).AsUInt32();
        Vector256<uint> u5 = Avx2.UnpackHigh(t4.AsUInt64(), t6.AsUInt64()).AsUInt32();
        Vector256<uint> u6 = Avx2.UnpackLow(t5.AsUInt64(), t7.AsUInt64()).AsUInt32();
        Vector256<uint> u7 = Avx2.UnpackHigh(t5.AsUInt64(), t7.AsUInt64()).AsUInt32();

        Vector256<uint> o0 = Avx2.Permute2x128(u0, u4, 0x20);
        Vector256<uint> o1 = Avx2.Permute2x128(u1, u5, 0x20);
        Vector256<uint> o2 = Avx2.Permute2x128(u2, u6, 0x20);
        Vector256<uint> o3 = Avx2.Permute2x128(u3, u7, 0x20);
        Vector256<uint> o4 = Avx2.Permute2x128(u0, u4, 0x31);
        Vector256<uint> o5 = Avx2.Permute2x128(u1, u5, 0x31);
        Vector256<uint> o6 = Avx2.Permute2x128(u2, u6, 0x31);
        Vector256<uint> o7 = Avx2.Permute2x128(u3, u7, 0x31);

        if (!reverseDstRowOrder)
        {
            o0.StoreUnsafe(ref dstRef, (nuint)(x * dstW + dstCol));
            o1.StoreUnsafe(ref dstRef, (nuint)((x + 1) * dstW + dstCol));
            o2.StoreUnsafe(ref dstRef, (nuint)((x + 2) * dstW + dstCol));
            o3.StoreUnsafe(ref dstRef, (nuint)((x + 3) * dstW + dstCol));
            o4.StoreUnsafe(ref dstRef, (nuint)((x + 4) * dstW + dstCol));
            o5.StoreUnsafe(ref dstRef, (nuint)((x + 5) * dstW + dstCol));
            o6.StoreUnsafe(ref dstRef, (nuint)((x + 6) * dstW + dstCol));
            o7.StoreUnsafe(ref dstRef, (nuint)((x + 7) * dstW + dstCol));
        }
        else
        {
            int rBase = dstH - 1 - x;
            o0.StoreUnsafe(ref dstRef, (nuint)(rBase * dstW + dstCol));
            o1.StoreUnsafe(ref dstRef, (nuint)((rBase - 1) * dstW + dstCol));
            o2.StoreUnsafe(ref dstRef, (nuint)((rBase - 2) * dstW + dstCol));
            o3.StoreUnsafe(ref dstRef, (nuint)((rBase - 3) * dstW + dstCol));
            o4.StoreUnsafe(ref dstRef, (nuint)((rBase - 4) * dstW + dstCol));
            o5.StoreUnsafe(ref dstRef, (nuint)((rBase - 5) * dstW + dstCol));
            o6.StoreUnsafe(ref dstRef, (nuint)((rBase - 6) * dstW + dstCol));
            o7.StoreUnsafe(ref dstRef, (nuint)((rBase - 7) * dstW + dstCol));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose4x4Sse2(
        ref uint srcRef,
        int srcW,
        ref uint dstRef,
        int dstW,
        int dstH,
        int x,
        int y,
        bool reverseInRow,
        bool reverseDstRowOrder)
    {
        Vector128<uint> r0, r1, r2, r3;
        int dstCol;

        if (!reverseInRow)
        {
            r0 = Vector128.LoadUnsafe(ref srcRef, (nuint)(y * srcW + x));
            r1 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 1) * srcW + x));
            r2 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 2) * srcW + x));
            r3 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 3) * srcW + x));
            dstCol = y;
        }
        else
        {
            r0 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 3) * srcW + x));
            r1 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 2) * srcW + x));
            r2 = Vector128.LoadUnsafe(ref srcRef, (nuint)((y + 1) * srcW + x));
            r3 = Vector128.LoadUnsafe(ref srcRef, (nuint)(y * srcW + x));
            dstCol = dstW - y - 4;
        }

        Vector128<uint> t0 = Sse2.UnpackLow(r0, r1);
        Vector128<uint> t1 = Sse2.UnpackHigh(r0, r1);
        Vector128<uint> t2 = Sse2.UnpackLow(r2, r3);
        Vector128<uint> t3 = Sse2.UnpackHigh(r2, r3);

        Vector128<uint> o0 = Sse2.UnpackLow(t0.AsUInt64(), t2.AsUInt64()).AsUInt32();
        Vector128<uint> o1 = Sse2.UnpackHigh(t0.AsUInt64(), t2.AsUInt64()).AsUInt32();
        Vector128<uint> o2 = Sse2.UnpackLow(t1.AsUInt64(), t3.AsUInt64()).AsUInt32();
        Vector128<uint> o3 = Sse2.UnpackHigh(t1.AsUInt64(), t3.AsUInt64()).AsUInt32();

        if (!reverseDstRowOrder)
        {
            o0.StoreUnsafe(ref dstRef, (nuint)(x * dstW + dstCol));
            o1.StoreUnsafe(ref dstRef, (nuint)((x + 1) * dstW + dstCol));
            o2.StoreUnsafe(ref dstRef, (nuint)((x + 2) * dstW + dstCol));
            o3.StoreUnsafe(ref dstRef, (nuint)((x + 3) * dstW + dstCol));
        }
        else
        {
            int rBase = dstH - 1 - x;
            o0.StoreUnsafe(ref dstRef, (nuint)(rBase * dstW + dstCol));
            o1.StoreUnsafe(ref dstRef, (nuint)((rBase - 1) * dstW + dstCol));
            o2.StoreUnsafe(ref dstRef, (nuint)((rBase - 2) * dstW + dstCol));
            o3.StoreUnsafe(ref dstRef, (nuint)((rBase - 3) * dstW + dstCol));
        }
    }

    private static ImageBuffer ResampleAffineCore(
        ImageBuffer source,
        int dstW,
        int dstH,
        double invM11,
        double invM12,
        double invM21,
        double invM22,
        double invM31,
        double invM32,
        ResizeMode mode,
        PixelData background)
    {
        ImageBuffer destination = ImageBuffer.CreateUninitialized(dstW, dstH);
        int srcW = source.Width;
        int srcH = source.Height;
        PixelData[] srcPixels = source.Pixels;
        PixelData[] dstPixels = destination.Pixels;

        ResizeMode effectiveMode = mode == ResizeMode.Area ? ResizeMode.Bilinear : mode;
        long totalDstPixels = (long)dstW * dstH;

        if (totalDstPixels < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1 || dstH < 2)
        {
            ProcessAffineBand(srcPixels, srcW, srcH, dstPixels, dstW, 0, dstH, invM11, invM12, invM21, invM22, invM31, invM32, effectiveMode, background);
            return destination;
        }

        int bandCount = Math.Min(dstH, Environment.ProcessorCount);
        int rowsPerBand = dstH / bandCount;
        int remainder = dstH % bandCount;

        Parallel.For(0, bandCount, b =>
        {
            int yStart = b * rowsPerBand + Math.Min(b, remainder);
            int yEnd = yStart + rowsPerBand + (b < remainder ? 1 : 0);
            ProcessAffineBand(srcPixels, srcW, srcH, dstPixels, dstW, yStart, yEnd, invM11, invM12, invM21, invM22, invM31, invM32, effectiveMode, background);
        });

        return destination;
    }

    private static void ProcessAffineBand(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        PixelData[] dstPixels,
        int dstW,
        int yStart,
        int yEnd,
        double a,
        double b,
        double invM21,
        double invM22,
        double invM31,
        double invM32,
        ResizeMode effectiveMode,
        PixelData background)
    {
        const double xMin = -0.5;
        const double yMin = -0.5;
        double xMax = srcW - 0.5;
        double yMax = srcH - 0.5;

        for (int dy = yStart; dy < yEnd; dy++)
        {
            Span<PixelData> dstRow = dstPixels.AsSpan(dy * dstW, dstW);
            double x0 = dy * invM21 + invM31;
            double y0 = dy * invM22 + invM32;

            if (!TryClipScanline(dstW, x0, a, y0, b, xMin, xMax, yMin, yMax, out int xStart, out int xEnd))
            {
                dstRow.Fill(background);
                continue;
            }

            if (xStart > 0)
                dstRow.Slice(0, xStart).Fill(background);

            if (xEnd + 1 < dstW)
                dstRow.Slice(xEnd + 1).Fill(background);

            Span<PixelData> activeDst = dstRow.Slice(xStart, xEnd - xStart + 1);
            double baseX = x0 + xStart * a;
            double baseY = y0 + xStart * b;

            switch (effectiveMode)
            {
                case ResizeMode.NearestNeighbor:
                    ResampleNearestSpan(srcPixels, srcW, srcH, activeDst, baseX, baseY, a, b);
                    break;
                case ResizeMode.Bicubic:
                    ResampleBicubicSpan(srcPixels, srcW, srcH, activeDst, baseX, baseY, a, b);
                    break;
                default:
                    ResampleBilinearSpan(srcPixels, srcW, srcH, activeDst, baseX, baseY, a, b);
                    break;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryClipScanline(
        int dstW,
        double x0,
        double a,
        double y0,
        double b,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        out int xStart,
        out int xEnd)
    {
        double tMin = 0.0;
        double tMax = dstW - 1;

        if (!ClipLinearAxis(dstW, x0, a, xMin, xMax, ref tMin, ref tMax) ||
            !ClipLinearAxis(dstW, y0, b, yMin, yMax, ref tMin, ref tMax) ||
            tMin > tMax + AngleTolerance)
        {
            xStart = 0;
            xEnd = -1;
            return false;
        }

        xStart = (int)Math.Clamp(Math.Ceiling(tMin) - 1.0, 0.0, dstW);
        xEnd = (int)Math.Clamp(Math.Floor(tMax) + 1.0, -1.0, dstW - 1);

        while (xStart <= xEnd && !IsInsideBounds(x0 + a * xStart, y0 + b * xStart, xMin, xMax, yMin, yMax))
            xStart++;

        while (xEnd >= xStart && !IsInsideBounds(x0 + a * xEnd, y0 + b * xEnd, xMin, xMax, yMin, yMax))
            xEnd--;

        return xStart <= xEnd;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ClipLinearAxis(
        int dstW,
        double c,
        double m,
        double lo,
        double hi,
        ref double tMin,
        ref double tMax)
    {
        if (Math.Abs(m) < SlopeEpsilon)
        {
            double cEnd = c + m * (dstW - 1);
            return !((c < lo && cEnd < lo) || (c > hi && cEnd > hi));
        }

        double t0 = (lo - c) / m;
        double t1 = (hi - c) / m;
        if (m < 0.0)
            (t0, t1) = (t1, t0);

        tMin = Math.Max(tMin, t0);
        tMax = Math.Min(tMax, t1);
        return tMin <= tMax + AngleTolerance;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsInsideBounds(double sx, double sy, double xMin, double xMax, double yMin, double yMax) =>
        sx >= xMin && sx <= xMax && sy >= yMin && sy <= yMax;

    private static void ResampleNearestSpan(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        Span<PixelData> dstSpan,
        double baseX,
        double baseY,
        double a,
        double b)
    {
        ref uint srcRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetArrayDataReference(srcPixels));
        ref uint dstRef = ref Unsafe.As<PixelData, uint>(ref MemoryMarshal.GetReference(dstSpan));

        double roundBaseX = baseX + 0.5;
        double roundBaseY = baseY + 0.5;
        int len = dstSpan.Length;
        int maxX = srcW - 1;
        int maxY = srcH - 1;
        int k = 0;

        if (Avx2.IsSupported && len >= 4)
        {
            Vector256<double> vBaseX = Vector256.Create(roundBaseX);
            Vector256<double> vBaseY = Vector256.Create(roundBaseY);
            Vector256<double> va = Vector256.Create(a);
            Vector256<double> vb = Vector256.Create(b);
            Vector256<double> vIdx = Vector256.Create(0.0, 1.0, 2.0, 3.0);
            Vector256<double> vFour = Vector256.Create(4.0);
            Vector128<int> vZero = Vector128<int>.Zero;
            Vector128<int> vMaxX = Vector128.Create(maxX);
            Vector128<int> vMaxY = Vector128.Create(maxY);
            Vector128<int> vSrcW = Vector128.Create(srcW);
            bool hasFma = Fma.IsSupported;

            int end = len - 4;
            for (; k <= end; k += 4)
            {
                Vector256<double> sx = hasFma ? Fma.MultiplyAdd(vIdx, va, vBaseX) : vBaseX + vIdx * va;
                Vector256<double> sy = hasFma ? Fma.MultiplyAdd(vIdx, vb, vBaseY) : vBaseY + vIdx * vb;

                Vector128<int> ix = Vector128.Min(Vector128.Max(Avx.ConvertToVector128Int32WithTruncation(sx), vZero), vMaxX);
                Vector128<int> iy = Vector128.Min(Vector128.Max(Avx.ConvertToVector128Int32WithTruncation(sy), vZero), vMaxY);
                Vector128<int> offsets = iy * vSrcW + ix;

                Unsafe.Add(ref dstRef, k) = Unsafe.Add(ref srcRef, offsets.GetElement(0));
                Unsafe.Add(ref dstRef, k + 1) = Unsafe.Add(ref srcRef, offsets.GetElement(1));
                Unsafe.Add(ref dstRef, k + 2) = Unsafe.Add(ref srcRef, offsets.GetElement(2));
                Unsafe.Add(ref dstRef, k + 3) = Unsafe.Add(ref srcRef, offsets.GetElement(3));

                vIdx += vFour;
            }
        }

        for (; k < len; k++)
        {
            int ix = Math.Clamp((int)Math.Floor(roundBaseX + k * a), 0, maxX);
            int iy = Math.Clamp((int)Math.Floor(roundBaseY + k * b), 0, maxY);
            Unsafe.Add(ref dstRef, k) = Unsafe.Add(ref srcRef, iy * srcW + ix);
        }
    }

    private static void ResampleBilinearSpan(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        Span<PixelData> dstSpan,
        double baseX,
        double baseY,
        double a,
        double b)
    {
        ref byte srcBytes = ref Unsafe.As<PixelData, byte>(ref MemoryMarshal.GetArrayDataReference(srcPixels));
        ref PixelData dstRef = ref MemoryMarshal.GetReference(dstSpan);

        Vector128<float> zero = Vector128<float>.Zero;
        Vector128<float> max255 = Vector128.Create(255.0f);
        Vector128<float> half = Vector128.Create(0.5f);

        int len = dstSpan.Length;
        int maxX = srcW - 1;
        int maxY = srcH - 1;
        bool useAvx2Pair = Avx2.IsSupported && BitConverter.IsLittleEndian;
        bool hasFma = Fma.IsSupported;

        for (int k = 0; k < len; k++)
        {
            double sx = baseX + k * a;
            double sy = baseY + k * b;
            int x0i = (int)Math.Floor(sx);
            int y0i = (int)Math.Floor(sy);
            float fx = (float)(sx - x0i);
            float fy = (float)(sy - y0i);

            Vector128<float> res;

            if (useAvx2Pair && (uint)x0i < (uint)maxX && (uint)y0i < (uint)maxY)
            {
                int row0ByteOff = (y0i * srcW + x0i) * 4;
                int row1ByteOff = row0ByteOff + srcW * 4;
                ulong pair0 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcBytes, row0ByteOff));
                ulong pair1 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcBytes, row1ByteOff));

                Vector256<float> px0 = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(pair0).AsByte()));
                Vector256<float> px1 = Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(pair1).AsByte()));
                Vector256<float> vert = hasFma
                    ? Fma.MultiplyAdd(px1 - px0, Vector256.Create(fy), px0)
                    : px0 + (px1 - px0) * fy;

                Vector128<float> left = vert.GetLower();
                Vector128<float> right = vert.GetUpper();
                res = hasFma
                    ? Fma.MultiplyAdd(right - left, Vector128.Create(fx), left)
                    : left + (right - left) * fx;
            }
            else
            {
                int cx0 = Math.Clamp(x0i, 0, maxX);
                int cx1 = Math.Clamp(x0i + 1, 0, maxX);
                int cy0 = Math.Clamp(y0i, 0, maxY);
                int cy1 = Math.Clamp(y0i + 1, 0, maxY);

                int r0Off = cy0 * srcW;
                int r1Off = cy1 * srcW;
                Vector128<float> p00 = LoadPixelAsVector128(ref srcBytes, r0Off + cx0);
                Vector128<float> p10 = LoadPixelAsVector128(ref srcBytes, r0Off + cx1);
                Vector128<float> p01 = LoadPixelAsVector128(ref srcBytes, r1Off + cx0);
                Vector128<float> p11 = LoadPixelAsVector128(ref srcBytes, r1Off + cx1);

                Vector128<float> top, bot;
                if (hasFma)
                {
                    Vector128<float> vfx = Vector128.Create(fx);
                    top = Fma.MultiplyAdd(p10 - p00, vfx, p00);
                    bot = Fma.MultiplyAdd(p11 - p01, vfx, p01);
                    res = Fma.MultiplyAdd(bot - top, Vector128.Create(fy), top);
                }
                else
                {
                    top = p00 + (p10 - p00) * fx;
                    bot = p01 + (p11 - p01) * fx;
                    res = top + (bot - top) * fy;
                }
            }

            StoreVector128ToPixel(res, zero, max255, half, ref Unsafe.Add(ref dstRef, k));
        }
    }

    private static void ResampleBicubicSpan(
        PixelData[] srcPixels,
        int srcW,
        int srcH,
        Span<PixelData> dstSpan,
        double baseX,
        double baseY,
        double a,
        double b)
    {
        ref byte srcBytes = ref Unsafe.As<PixelData, byte>(ref MemoryMarshal.GetArrayDataReference(srcPixels));
        ref PixelData dstRef = ref MemoryMarshal.GetReference(dstSpan);

        Vector128<float> zero = Vector128<float>.Zero;
        Vector128<float> max255 = Vector128.Create(255.0f);
        Vector128<float> half = Vector128.Create(0.5f);

        Vector128<float> c3 = Vector128.Create(-0.5f, 1.5f, -1.5f, 0.5f);
        Vector128<float> c2 = Vector128.Create(1.0f, -2.5f, 2.0f, -0.5f);
        Vector128<float> c1 = Vector128.Create(-0.5f, 0.0f, 0.5f, 0.0f);
        Vector128<float> c0 = Vector128.Create(0.0f, 1.0f, 0.0f, 0.0f);

        Vector512<int> shufW512 = Vector512.Create(0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3);
        bool useAvx512 = Avx512F.IsSupported && BitConverter.IsLittleEndian;
        bool useAvx2 = Avx2.IsSupported && BitConverter.IsLittleEndian;
        bool hasFma = Fma.IsSupported;
        bool interiorEligible = srcW >= 4 && srcH >= 4;

        int len = dstSpan.Length;
        int maxX = srcW - 1;
        int maxY = srcH - 1;
        int xInteriorLimit = srcW - 4;
        int yInteriorLimit = srcH - 4;

        for (int k = 0; k < len; k++)
        {
            double sx = baseX + k * a;
            double sy = baseY + k * b;
            int xBase = (int)Math.Floor(sx);
            int yBase = (int)Math.Floor(sy);
            float tx = (float)(sx - xBase);
            float ty = (float)(sy - yBase);

            Vector128<float> wx = ComputeCatmullRomWeights(tx, c3, c2, c1, c0, hasFma);
            Vector128<float> wy = ComputeCatmullRomWeights(ty, c3, c2, c1, c0, hasFma);
            Vector128<float> res;

            if (interiorEligible &&
                (uint)(xBase - 1) <= (uint)xInteriorLimit &&
                (uint)(yBase - 1) <= (uint)yInteriorLimit)
            {
                int rowByteStride = srcW * 4;
                int byteOff = ((yBase - 1) * srcW + (xBase - 1)) * 4;

                if (useAvx512)
                {
                    Vector512<float> px0 = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcBytes, (nuint)byteOff)));
                    Vector512<float> px1 = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcBytes, (nuint)(byteOff + rowByteStride))));
                    Vector512<float> px2 = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcBytes, (nuint)(byteOff + rowByteStride * 2))));
                    Vector512<float> px3 = Vector512.ConvertToSingle(Avx512F.ConvertToVector512Int32(Vector128.LoadUnsafe(ref srcBytes, (nuint)(byteOff + rowByteStride * 3))));

                    Vector512<float> colSums = px0 * wy.GetElement(0);
                    colSums = Avx512F.FusedMultiplyAdd(px1, Vector512.Create(wy.GetElement(1)), colSums);
                    colSums = Avx512F.FusedMultiplyAdd(px2, Vector512.Create(wy.GetElement(2)), colSums);
                    colSums = Avx512F.FusedMultiplyAdd(px3, Vector512.Create(wy.GetElement(3)), colSums);

                    Vector512<float> wxExpanded = Vector512.Shuffle(wx.ToVector256Unsafe().ToVector512Unsafe(), shufW512);
                    Vector512<float> weighted = colSums * wxExpanded;
                    Vector256<float> s256 = weighted.GetLower() + weighted.GetUpper();
                    res = s256.GetLower() + s256.GetUpper();
                }
                else if (useAvx2)
                {
                    Vector256<float> wy0 = Vector256.Create(wy.GetElement(0));
                    Vector256<float> wy1 = Vector256.Create(wy.GetElement(1));
                    Vector256<float> wy2 = Vector256.Create(wy.GetElement(2));
                    Vector256<float> wy3 = Vector256.Create(wy.GetElement(3));

                    Vector256<float> leftSum = Load2PixelsAsVector256(ref srcBytes, byteOff) * wy0;
                    Vector256<float> rightSum = Load2PixelsAsVector256(ref srcBytes, byteOff + 8) * wy0;

                    int off1 = byteOff + rowByteStride;
                    Vector256<float> l1 = Load2PixelsAsVector256(ref srcBytes, off1);
                    Vector256<float> r1 = Load2PixelsAsVector256(ref srcBytes, off1 + 8);
                    leftSum = hasFma ? Fma.MultiplyAdd(l1, wy1, leftSum) : leftSum + l1 * wy1;
                    rightSum = hasFma ? Fma.MultiplyAdd(r1, wy1, rightSum) : rightSum + r1 * wy1;

                    int off2 = off1 + rowByteStride;
                    Vector256<float> l2 = Load2PixelsAsVector256(ref srcBytes, off2);
                    Vector256<float> r2 = Load2PixelsAsVector256(ref srcBytes, off2 + 8);
                    leftSum = hasFma ? Fma.MultiplyAdd(l2, wy2, leftSum) : leftSum + l2 * wy2;
                    rightSum = hasFma ? Fma.MultiplyAdd(r2, wy2, rightSum) : rightSum + r2 * wy2;

                    int off3 = off2 + rowByteStride;
                    Vector256<float> l3 = Load2PixelsAsVector256(ref srcBytes, off3);
                    Vector256<float> r3 = Load2PixelsAsVector256(ref srcBytes, off3 + 8);
                    leftSum = hasFma ? Fma.MultiplyAdd(l3, wy3, leftSum) : leftSum + l3 * wy3;
                    rightSum = hasFma ? Fma.MultiplyAdd(r3, wy3, rightSum) : rightSum + r3 * wy3;

                    Vector256<float> wx01 = Vector256.Create(Vector128.Create(wx.GetElement(0)), Vector128.Create(wx.GetElement(1)));
                    Vector256<float> wx23 = Vector256.Create(Vector128.Create(wx.GetElement(2)), Vector128.Create(wx.GetElement(3)));
                    Vector256<float> combined = hasFma
                        ? Fma.MultiplyAdd(rightSum, wx23, leftSum * wx01)
                        : leftSum * wx01 + rightSum * wx23;

                    res = combined.GetLower() + combined.GetUpper();
                }
                else
                {
                    res = SampleBicubic4x4ScalarCoords(ref srcBytes, srcW, xBase - 1, xBase, xBase + 1, xBase + 2, yBase - 1, yBase, yBase + 1, yBase + 2, wx, wy, hasFma);
                }
            }
            else
            {
                int cx0 = Math.Clamp(xBase - 1, 0, maxX);
                int cx1 = Math.Clamp(xBase, 0, maxX);
                int cx2 = Math.Clamp(xBase + 1, 0, maxX);
                int cx3 = Math.Clamp(xBase + 2, 0, maxX);
                int cy0 = Math.Clamp(yBase - 1, 0, maxY);
                int cy1 = Math.Clamp(yBase, 0, maxY);
                int cy2 = Math.Clamp(yBase + 1, 0, maxY);
                int cy3 = Math.Clamp(yBase + 2, 0, maxY);

                res = SampleBicubic4x4ScalarCoords(ref srcBytes, srcW, cx0, cx1, cx2, cx3, cy0, cy1, cy2, cy3, wx, wy, hasFma);
            }

            StoreVector128ToPixel(res, zero, max255, half, ref Unsafe.Add(ref dstRef, k));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> ComputeCatmullRomWeights(
        float t,
        Vector128<float> c3,
        Vector128<float> c2,
        Vector128<float> c1,
        Vector128<float> c0,
        bool hasFma)
    {
        if (hasFma)
        {
            Vector128<float> vt = Vector128.Create(t);
            Vector128<float> w = Fma.MultiplyAdd(c3, vt, c2);
            w = Fma.MultiplyAdd(w, vt, c1);
            return Fma.MultiplyAdd(w, vt, c0);
        }

        return ((c3 * t + c2) * t + c1) * t + c0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> SampleBicubic4x4ScalarCoords(
        ref byte srcBytes,
        int srcW,
        int cx0,
        int cx1,
        int cx2,
        int cx3,
        int cy0,
        int cy1,
        int cy2,
        int cy3,
        Vector128<float> wx,
        Vector128<float> wy,
        bool hasFma)
    {
        Vector128<float> r0 = SampleBicubicRow(ref srcBytes, cy0 * srcW, cx0, cx1, cx2, cx3, wx, hasFma);
        Vector128<float> r1 = SampleBicubicRow(ref srcBytes, cy1 * srcW, cx0, cx1, cx2, cx3, wx, hasFma);
        Vector128<float> r2 = SampleBicubicRow(ref srcBytes, cy2 * srcW, cx0, cx1, cx2, cx3, wx, hasFma);
        Vector128<float> r3 = SampleBicubicRow(ref srcBytes, cy3 * srcW, cx0, cx1, cx2, cx3, wx, hasFma);

        if (hasFma)
        {
            Vector128<float> acc = r0 * wy.GetElement(0);
            acc = Fma.MultiplyAdd(r1, Vector128.Create(wy.GetElement(1)), acc);
            acc = Fma.MultiplyAdd(r2, Vector128.Create(wy.GetElement(2)), acc);
            return Fma.MultiplyAdd(r3, Vector128.Create(wy.GetElement(3)), acc);
        }

        return r0 * wy.GetElement(0)
             + r1 * wy.GetElement(1)
             + r2 * wy.GetElement(2)
             + r3 * wy.GetElement(3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> SampleBicubicRow(
        ref byte srcBytes,
        int rowOffset,
        int cx0,
        int cx1,
        int cx2,
        int cx3,
        Vector128<float> wx,
        bool hasFma)
    {
        Vector128<float> p0 = LoadPixelAsVector128(ref srcBytes, rowOffset + cx0);
        Vector128<float> p1 = LoadPixelAsVector128(ref srcBytes, rowOffset + cx1);
        Vector128<float> p2 = LoadPixelAsVector128(ref srcBytes, rowOffset + cx2);
        Vector128<float> p3 = LoadPixelAsVector128(ref srcBytes, rowOffset + cx3);

        if (hasFma)
        {
            Vector128<float> acc = p0 * wx.GetElement(0);
            acc = Fma.MultiplyAdd(p1, Vector128.Create(wx.GetElement(1)), acc);
            acc = Fma.MultiplyAdd(p2, Vector128.Create(wx.GetElement(2)), acc);
            return Fma.MultiplyAdd(p3, Vector128.Create(wx.GetElement(3)), acc);
        }

        return p0 * wx.GetElement(0)
             + p1 * wx.GetElement(1)
             + p2 * wx.GetElement(2)
             + p3 * wx.GetElement(3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Load2PixelsAsVector256(ref byte srcBytes, int byteOffset)
    {
        ulong raw2 = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref srcBytes, byteOffset));
        return Vector256.ConvertToSingle(Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(raw2).AsByte()));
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreVector128ToPixel(
        Vector128<float> acc,
        Vector128<float> zero,
        Vector128<float> max255,
        Vector128<float> half,
        ref PixelData dstPixel)
    {
        if (Sse2.IsSupported && BitConverter.IsLittleEndian)
        {
            Vector128<float> clamped = Vector128.Min(Vector128.Max(acc, zero), max255) + half;
            Vector128<int> ints = Sse2.ConvertToVector128Int32WithTruncation(clamped);
            Vector128<short> s16 = Sse2.PackSignedSaturate(ints, ints);
            Vector128<byte> u8 = Sse2.PackUnsignedSaturate(s16, s16);
            Unsafe.As<PixelData, uint>(ref dstPixel) = u8.AsUInt32().GetElement(0);
            return;
        }

        dstPixel = new PixelData(
            (byte)(Math.Clamp(acc.GetElement(0), 0.0f, 255.0f) + 0.5f),
            (byte)(Math.Clamp(acc.GetElement(1), 0.0f, 255.0f) + 0.5f),
            (byte)(Math.Clamp(acc.GetElement(2), 0.0f, 255.0f) + 0.5f),
            (byte)(Math.Clamp(acc.GetElement(3), 0.0f, 255.0f) + 0.5f));
    }
}
