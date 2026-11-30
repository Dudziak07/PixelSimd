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

    /// <summary>
    /// Initializes a new <see cref="SharpenFilter"/> with <see cref="BorderMode.Clamp"/> border handling.
    /// </summary>
    public SharpenFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="SharpenFilter"/> with the specified border handling mode.
    /// </summary>
    /// <param name="borderMode">The border handling mode for out-of-bounds pixels.</param>
    public SharpenFilter(BorderMode borderMode) : base(borderMode)
    {
    }

    /// <inheritdoc />
    public override void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySharpen3x3(buffer, BorderMode);
    }
}
