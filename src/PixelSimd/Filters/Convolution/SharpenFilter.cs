using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated 3x3 sharpen filter in place while preserving alpha.
/// </summary>
public sealed class SharpenFilter : ConvolutionFilterBase
{
    /// <inheritdoc />
    protected override double[,] Kernel { get; } =
    {
        {  0, -1,  0 },
        { -1,  5, -1 },
        {  0, -1,  0 }
    };

    /// <inheritdoc />
    public override void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySharpen3x3(buffer);
    }
}
