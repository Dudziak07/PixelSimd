using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated 3x3 Sobel gradient magnitude edge detection filter in place while preserving alpha.
/// </summary>
public sealed class SobelEdgeFilter : IFilter
{
    private BorderMode _borderMode = BorderMode.Reflect;

    /// <summary>
    /// Gets or sets how out-of-bounds pixels at image borders are handled. Defaults to <see cref="BorderMode.Reflect"/>.
    /// </summary>
    public BorderMode BorderMode
    {
        get => _borderMode;
        set => _borderMode = ConvolutionSimdHelper.ValidateBorderMode(value);
    }

    /// <summary>
    /// Initializes a new <see cref="SobelEdgeFilter"/> with <see cref="BorderMode.Reflect"/> border handling.
    /// </summary>
    public SobelEdgeFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="SobelEdgeFilter"/> with the specified border handling mode.
    /// </summary>
    /// <param name="borderMode">The border handling mode for out-of-bounds pixels.</param>
    public SobelEdgeFilter(BorderMode borderMode)
    {
        _borderMode = ConvolutionSimdHelper.ValidateBorderMode(borderMode);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySobel3x3(buffer, _borderMode);
    }
}
