namespace PixelSimd.Filters;

/// <summary>
/// Inverts the R, G, and B channels of an image in place while preserving alpha.
/// </summary>
public sealed class NegativeFilter : IFilter
{
    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplyNegative(slice));
    }
}
