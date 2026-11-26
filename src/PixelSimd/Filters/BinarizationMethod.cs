namespace PixelSimd.Filters;

/// <summary>
/// Specifies the thresholding algorithm used by <see cref="BinaryFilter"/>.
/// </summary>
public enum BinarizationMethod
{
    /// <summary>
    /// Uses an explicit user-configured threshold in the range 0-255.
    /// </summary>
    Manual,

    /// <summary>
    /// Selects a threshold so that the configured fraction of pixels falls at or below it.
    /// </summary>
    PercentBlack,

    /// <summary>
    /// Iteratively computes the midpoint between background and foreground class means.
    /// </summary>
    MeanIterative,

    /// <summary>
    /// Computes the threshold that maximizes between-class variance (Otsu's method).
    /// </summary>
    Otsu
}
