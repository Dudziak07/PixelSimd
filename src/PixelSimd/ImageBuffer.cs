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
}
