namespace PixelSimd.Filters;

/// <summary>
/// Applies power-law gamma correction to R, G, and B channels using a precomputed 256-entry lookup table while preserving alpha.
/// </summary>
public sealed class GammaFilter : IFilter
{
    private const double MinGamma = 0.01;
    private const double MaxGamma = 10.0;

    private readonly byte[] _lut = new byte[256];
    private double _gamma = 1.0;

    /// <summary>
    /// Gets or sets the gamma exponent, clamped to [0.01, 10.0] (NaN maps to 1.0). Defaults to 1.0.
    /// Values greater than 1.0 brighten midtones; values less than 1.0 darken midtones.
    /// </summary>
    public double Gamma
    {
        get => _gamma;
        set
        {
            double clamped = NormalizeGamma(value);
            if (Math.Abs(_gamma - clamped) >= 1e-9)
            {
                _gamma = clamped;
                RebuildLut();
            }
        }
    }

    /// <summary>
    /// Initializes a new <see cref="GammaFilter"/> with neutral gamma (1.0).
    /// </summary>
    public GammaFilter()
    {
        RebuildLut();
    }

    /// <summary>
    /// Initializes a new <see cref="GammaFilter"/> with the specified gamma exponent.
    /// </summary>
    /// <param name="gamma">Gamma exponent, clamped to [0.01, 10.0] (NaN maps to 1.0).</param>
    public GammaFilter(double gamma)
    {
        _gamma = NormalizeGamma(gamma);
        RebuildLut();
    }

    private static double NormalizeGamma(double value) =>
        double.IsNaN(value) ? 1.0 : Math.Clamp(value, MinGamma, MaxGamma);

    private void RebuildLut()
    {
        double invGamma = 1.0 / _gamma;
        for (int i = 0; i < 256; i++)
            _lut[i] = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Pow(i / 255.0, invGamma)), 0, 255);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (Math.Abs(_gamma - 1.0) < 1e-6)
            return;

        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, _lut, static (slice, lut) =>
            PixelOperations.ApplyLut(slice, lut));
    }
}
