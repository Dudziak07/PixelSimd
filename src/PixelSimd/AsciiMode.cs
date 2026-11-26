namespace PixelSimd;

/// <summary>
/// Specifies the character ramp complexity used by <see cref="AsciiConverter"/>.
/// </summary>
public enum AsciiMode
{
    /// <summary>
    /// Uses <see cref="AsciiCharacterRamps.Binary"/>.
    /// </summary>
    Binary,

    /// <summary>
    /// Uses <see cref="AsciiCharacterRamps.Simple"/>.
    /// </summary>
    Simple,

    /// <summary>
    /// Uses <see cref="AsciiCharacterRamps.Full"/>.
    /// </summary>
    Full
}
