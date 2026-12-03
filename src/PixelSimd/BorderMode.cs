namespace PixelSimd;

/// <summary>
/// Specifies how out-of-bounds pixels are handled at image borders by spatial neighborhood filters.
/// </summary>
public enum BorderMode
{
    /// <summary>
    /// Clamps out-of-bounds coordinates to the nearest edge pixel (<c>a | a b c d | d</c>).
    /// Standard default for smoothing, sharpening, and rank filters.
    /// </summary>
    Clamp,

    /// <summary>
    /// Reflects out-of-bounds coordinates around the edge pixel without duplicating it (<c>c b | a b c d | c b</c>).
    /// Standard default for edge detection filters.
    /// </summary>
    Reflect,

    /// <summary>
    /// Leaves the outer <c>radius = KernelSize / 2</c> border pixels unchanged.
    /// If the image width or height is smaller than <c>KernelSize</c>, the filter is a no-op.
    /// </summary>
    Preserve
}
