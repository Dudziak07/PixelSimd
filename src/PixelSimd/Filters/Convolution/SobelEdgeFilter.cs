using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated 3x3 Sobel gradient magnitude edge detection filter in place while preserving alpha.
/// </summary>
public sealed class SobelEdgeFilter : IFilter
{
    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySobel3x3(buffer);
    }
}
