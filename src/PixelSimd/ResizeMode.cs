namespace PixelSimd;

/// <summary>
/// Specifies the resampling algorithm used by <see cref="ImageResizer"/>.
/// </summary>
public enum ResizeMode
{
    /// <summary>
    /// Fast nearest-neighbor point sampling.
    /// </summary>
    NearestNeighbor,

    /// <summary>
    /// Separable 2-tap linear interpolation.
    /// </summary>
    Bilinear,

    /// <summary>
    /// Separable 4-tap Catmull-Rom bicubic interpolation (<c>a = -0.5</c>).
    /// </summary>
    Bicubic,

    /// <summary>
    /// Exact box-area averaging for downscaling (with bilinear interpolation for any upscaled axis).
    /// </summary>
    Area
}
