namespace PixelSimd.Filters;

/// <summary>
/// Applies a sepia tone color matrix to an image in place while preserving alpha.
/// </summary>
public sealed class SepiaFilter : IFilter
{
    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplySepia(slice));
    }
}
