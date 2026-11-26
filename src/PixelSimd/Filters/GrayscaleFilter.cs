namespace PixelSimd.Filters;

/// <summary>
/// Converts an image to Rec. 601 grayscale in place while preserving alpha.
/// </summary>
public sealed class GrayscaleFilter : IFilter
{
    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplyGrayscale(slice));
    }
}
