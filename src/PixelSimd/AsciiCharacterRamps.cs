namespace PixelSimd;

/// <summary>
/// Defines character ramps ordered from darkest to brightest for ASCII art rendering.
/// </summary>
public static class AsciiCharacterRamps
{
    /// <summary>
    /// Two-level binary character ramp (<c>"# "</c>).
    /// </summary>
    public const string Binary = "# ";

    /// <summary>
    /// Ten-level compact character ramp (<c>"#@%=+*:-. "</c>).
    /// </summary>
    public const string Simple = "#@%=+*:-. ";

    /// <summary>
    /// Full 66-character high-detail ASCII ramp.
    /// </summary>
    public const string Full = @"$@BPWMQHDkhqdpbwmZ0OLCJUYXzcvunxrjft/\|()1{}[]?-_+~<>i!lI;:,""^`'. ";
}
