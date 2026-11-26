namespace PixelSimd;

/// <summary>
/// Represents an in-memory row-major 2D image buffer of <see cref="PixelData"/> elements.
/// </summary>
public sealed class ImageBuffer
{
    /// <summary>
    /// Gets the image width in pixels.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the image height in pixels.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the backing row-major pixel array.
    /// </summary>
    public PixelData[] Pixels { get; }

    /// <summary>
    /// Initializes a new <see cref="ImageBuffer"/> wrapping an existing pixel array.
    /// </summary>
    /// <param name="width">Image width in pixels (must be non-negative).</param>
    /// <param name="height">Image height in pixels (must be non-negative).</param>
    /// <param name="pixels">Row-major pixel array of length at least <c>width * height</c>.</param>
    public ImageBuffer(int width, int height, PixelData[] pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentNullException.ThrowIfNull(pixels);

        long required = (long)width * height;
        if (pixels.Length < required)
            throw new ArgumentException($"Pixel array length ({pixels.Length}) is smaller than width * height ({required}).", nameof(pixels));

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// <summary>
    /// Allocates a new <see cref="ImageBuffer"/> with an uninitialized pixel array to avoid zero-fill overhead when every pixel will be overwritten.
    /// </summary>
    /// <param name="width">Image width in pixels (must be non-negative).</param>
    /// <param name="height">Image height in pixels (must be non-negative).</param>
    /// <returns>A newly allocated <see cref="ImageBuffer"/>.</returns>
    public static ImageBuffer CreateUninitialized(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);

        long count = (long)width * height;
        if (count > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions exceed maximum array length.");

        PixelData[] pixels = count == 0 ? [] : GC.AllocateUninitializedArray<PixelData>((int)count);
        return new ImageBuffer(width, height, pixels);
    }

    /// <summary>
    /// Allocates a new zero-initialized <see cref="ImageBuffer"/> with the specified dimensions.
    /// </summary>
    /// <param name="width">Image width in pixels (must be non-negative).</param>
    /// <param name="height">Image height in pixels (must be non-negative).</param>
    /// <returns>A newly allocated, zero-initialized <see cref="ImageBuffer"/>.</returns>
    public static ImageBuffer Create(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);

        long count = (long)width * height;
        if (count > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions exceed maximum array length.");

        PixelData[] pixels = count == 0 ? [] : new PixelData[(int)count];
        return new ImageBuffer(width, height, pixels);
    }

    /// <summary>
    /// Returns a writable <see cref="Span{T}"/> covering the active <c>Width * Height</c> pixels.
    /// </summary>
    /// <returns>A span over the active image pixels.</returns>
    public Span<PixelData> AsSpan() => Pixels.AsSpan(0, Width * Height);

    /// <summary>
    /// Returns a read-only <see cref="ReadOnlySpan{T}"/> covering the active <c>Width * Height</c> pixels.
    /// </summary>
    /// <returns>A read-only span over the active image pixels.</returns>
    public ReadOnlySpan<PixelData> AsReadOnlySpan() => Pixels.AsSpan(0, Width * Height);

    /// <summary>
    /// Returns a writable <see cref="Span{T}"/> covering row <paramref name="y"/>.
    /// </summary>
    /// <param name="y">Zero-based row index.</param>
    /// <returns>A span of length <see cref="Width"/> for the requested row.</returns>
    public Span<PixelData> GetRowSpan(int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        return Pixels.AsSpan(y * Width, Width);
    }

    /// <summary>
    /// Creates a deep copy of this <see cref="ImageBuffer"/>.
    /// </summary>
    /// <returns>A new <see cref="ImageBuffer"/> containing a copy of the active pixels.</returns>
    public ImageBuffer Clone()
    {
        ImageBuffer clone = CreateUninitialized(Width, Height);
        AsReadOnlySpan().CopyTo(clone.AsSpan());
        return clone;
    }
}
