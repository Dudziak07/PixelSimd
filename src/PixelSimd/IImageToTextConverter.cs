namespace PixelSimd;

/// <summary>
/// Defines a converter that renders an <see cref="ImageBuffer"/> as a text representation.
/// </summary>
public interface IImageToTextConverter
{
    /// <summary>
    /// Converts the specified image buffer to text using the converter's configured settings.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>The rendered text representation of the image.</returns>
    string Convert(ImageBuffer buffer);

    /// <summary>
    /// Converts the specified image buffer to text using the given block size.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="blockSize">The pixel sampling step size per character.</param>
    /// <returns>The rendered text representation of the image.</returns>
    string Convert(ImageBuffer buffer, int blockSize);
}
