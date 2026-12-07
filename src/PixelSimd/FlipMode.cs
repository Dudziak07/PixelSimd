namespace PixelSimd;

/// <summary>
/// Specifies the axis or axes along which an image is mirrored.
/// </summary>
public enum FlipMode
{
    /// <summary>
    /// Mirrors the image horizontally (left-to-right).
    /// </summary>
    Horizontal,

    /// <summary>
    /// Mirrors the image vertically (top-to-bottom).
    /// </summary>
    Vertical,

    /// <summary>
    /// Mirrors the image both horizontally and vertically (equivalent to a 180-degree rotation).
    /// </summary>
    Both
}
