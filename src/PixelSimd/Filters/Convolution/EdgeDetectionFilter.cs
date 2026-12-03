using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated 3x3 Laplacian edge detection filter in place while preserving alpha.
/// </summary>
public sealed class EdgeDetectionFilter : ConvolutionFilterBase
{
    /// <summary>
    /// Initializes a new <see cref="EdgeDetectionFilter"/> with <see cref="BorderMode.Reflect"/> border handling.
    /// </summary>
    public EdgeDetectionFilter() : base(BorderMode.Reflect)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="EdgeDetectionFilter"/> with the specified border handling mode.
    /// </summary>
    /// <param name="borderMode">How out-of-bounds border pixels are handled.</param>
    public EdgeDetectionFilter(BorderMode borderMode) : base(borderMode)
    {
    }

    /// <inheritdoc />
    protected override double[,] Kernel { get; } =
    {
        { -1, -1, -1 },
        { -1,  8, -1 },
        { -1, -1, -1 }
    };

    /// <inheritdoc />
    protected override bool UseAbsoluteValue => true;

    /// <inheritdoc />
    public override void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplyEdgeDetection3x3(buffer, BorderMode);
    }
}
