using System.Runtime.InteropServices;

namespace PixelSimd;

/// <summary>
/// Represents a 32-bit RGBA pixel stored sequentially as 4 bytes (R, G, B, A).
/// </summary>
/// <param name="R">Red channel intensity (0-255).</param>
/// <param name="G">Green channel intensity (0-255).</param>
/// <param name="B">Blue channel intensity (0-255).</param>
/// <param name="A">Alpha channel opacity (0-255).</param>
[StructLayout(LayoutKind.Sequential, Size = 4)]
public readonly record struct PixelData(byte R, byte G, byte B, byte A);
