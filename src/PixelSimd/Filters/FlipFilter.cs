using System.Runtime.CompilerServices;

namespace PixelSimd.Filters;

/// <summary>
/// Mirrors an <see cref="ImageBuffer"/> in place horizontally, vertically, or along both axes using SIMD shuffling.
/// </summary>
public sealed class FlipFilter : IFilter
{
    private FlipMode _mode;

    /// <summary>
    /// Gets or sets the flip axis mode. Defaults to <see cref="FlipMode.Horizontal"/>.
    /// </summary>
    public FlipMode Mode
    {
        get => _mode;
        set => _mode = ValidateFlipMode(value);
    }

    /// <summary>
    /// Initializes a new <see cref="FlipFilter"/> with the specified flip mode.
    /// </summary>
    /// <param name="mode">The axis or axes along which to mirror the image. Defaults to <see cref="FlipMode.Horizontal"/>.</param>
    public FlipFilter(FlipMode mode = FlipMode.Horizontal)
    {
        _mode = ValidateFlipMode(mode);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (buffer.Width <= 0 || buffer.Height <= 0)
            return;

        switch (_mode)
        {
            case FlipMode.Horizontal:
                PixelOperations.ApplyFlipHorizontal(buffer);
                break;
            case FlipMode.Vertical:
                PixelOperations.ApplyFlipVertical(buffer);
                break;
            case FlipMode.Both:
                PixelOperations.ApplyFlipBoth(buffer);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FlipMode ValidateFlipMode(
        FlipMode mode,
        [CallerArgumentExpression(nameof(mode))] string? paramName = null)
    {
        if ((uint)mode > (uint)FlipMode.Both)
            throw new ArgumentOutOfRangeException(paramName, mode, "Unsupported flip mode.");
        return mode;
    }
}
