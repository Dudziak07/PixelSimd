namespace PixelSimd;

/// <summary>
/// Defines an in-place image filter that mutates an <see cref="ImageBuffer"/>.
/// </summary>
public interface IFilter
{
    /// <summary>
    /// Applies the filter in place to the specified image buffer.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    void Apply(ImageBuffer buffer);
}
