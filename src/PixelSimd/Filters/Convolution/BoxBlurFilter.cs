using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated 3x3 box blur filter in place while preserving alpha.
/// </summary>
public sealed class BoxBlurFilter : ConvolutionFilterBase
{
    /// <inheritdoc />
    protected override double[,] Kernel { get; } =
    {
        { 1, 1, 1 },
        { 1, 1, 1 },
        { 1, 1, 1 }
    };

    /// <inheritdoc />
    protected override double Factor => 1.0 / 9.0;

    /// <inheritdoc />
    public override void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplyBoxBlur3x3(buffer);
    }
}
