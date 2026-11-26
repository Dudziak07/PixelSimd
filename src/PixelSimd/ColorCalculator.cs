using System.Runtime.CompilerServices;

namespace PixelSimd;

/// <summary>
/// Provides scalar color conversion helpers.
/// </summary>
public static class ColorCalculator
{
    /// <summary>
    /// Computes the Rec. 601 perceptual luminance (grayscale) value for an RGBA pixel.
    /// </summary>
    /// <param name="pixel">The source pixel.</param>
    /// <returns>The grayscale intensity in the range 0-255.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ToGrayscale(PixelData pixel) => (byte)(0.299 * pixel.R + 0.587 * pixel.G + 0.114 * pixel.B);
}
