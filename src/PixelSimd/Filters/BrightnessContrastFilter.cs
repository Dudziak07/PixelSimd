namespace PixelSimd.Filters;

/// <summary>
/// Adjusts image brightness and contrast using a precomputed 256-entry lookup table.
/// </summary>
public sealed class BrightnessContrastFilter : IFilter
{
    private readonly byte[] _lut = new byte[256];
    private int _brightness;
    private double _contrast = 1.0;

    /// <summary>
    /// Gets or sets the brightness offset, clamped to [-255, 255]. Defaults to 0.
    /// </summary>
    public int Brightness
    {
        get => _brightness;
        set
        {
            int clamped = Math.Clamp(value, -255, 255);
            if (_brightness != clamped)
            {
                _brightness = clamped;
                RebuildLut();
            }
        }
    }

    /// <summary>
    /// Gets or sets the contrast multiplier, clamped to [0.0, 3.0] (NaN maps to 1.0). Defaults to 1.0.
    /// </summary>
    public double Contrast
    {
        get => _contrast;
        set
        {
            double clamped = double.IsNaN(value) ? 1.0 : Math.Clamp(value, 0.0, 3.0);
            if (Math.Abs(_contrast - clamped) >= 1e-9)
            {
                _contrast = clamped;
                RebuildLut();
            }
        }
    }

    /// <summary>
    /// Initializes a new <see cref="BrightnessContrastFilter"/> with neutral brightness (0) and contrast (1.0).
    /// </summary>
    public BrightnessContrastFilter()
    {
        RebuildLut();
    }

    /// <summary>
    /// Initializes a new <see cref="BrightnessContrastFilter"/> with the specified brightness and contrast.
    /// </summary>
    /// <param name="brightness">Brightness offset in the range [-255, 255].</param>
    /// <param name="contrast">Contrast multiplier in the range [0.0, 3.0].</param>
    public BrightnessContrastFilter(int brightness, double contrast = 1.0)
    {
        _brightness = Math.Clamp(brightness, -255, 255);
        _contrast = double.IsNaN(contrast) ? 1.0 : Math.Clamp(contrast, 0.0, 3.0);
        RebuildLut();
    }

    private void RebuildLut()
    {
        for (int i = 0; i < 256; i++)
            _lut[i] = (byte)Math.Clamp((int)Math.Round((i - 128) * _contrast + 128 + _brightness), 0, 255);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (_brightness == 0 && Math.Abs(_contrast - 1.0) < 1e-6)
            return;

        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, _lut, static (slice, lut) =>
            PixelOperations.ApplyLut(slice, lut));
    }
}
