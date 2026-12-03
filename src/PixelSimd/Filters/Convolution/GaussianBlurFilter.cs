using System.Buffers;
using System.Runtime.CompilerServices;
using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated separable Gaussian blur filter in place while preserving alpha.
/// </summary>
public sealed class GaussianBlurFilter : ConvolutionFilterBase
{
    private double _sigma = 1.4;
    private int _kernelSize = 5;
    private double[,]? _kernel;
    private float[] _kernel1D;
    private double? _factor;

    /// <summary>
    /// Gets or sets the Gaussian standard deviation, clamped to [0.1, 10.0] (NaN maps to 1.4). Defaults to 1.4.
    /// </summary>
    public double Sigma
    {
        get => _sigma;
        set
        {
            double clamped = NormalizeSigma(value);
            if (Math.Abs(_sigma - clamped) >= 1e-9)
            {
                _sigma = clamped;
                RegenerateKernel();
            }
        }
    }

    /// <summary>
    /// Gets or sets the odd convolution kernel size, clamped to [3, 63]. Even values are rounded up to the next odd integer. Defaults to 5.
    /// </summary>
    public int KernelSize
    {
        get => _kernelSize;
        set
        {
            int newSize = NormalizeKernelSize(value);
            if (_kernelSize != newSize)
            {
                _kernelSize = newSize;
                RegenerateKernel();
            }
        }
    }

    /// <inheritdoc />
    protected override double[,] Kernel => _kernel ??= GenerateGaussianKernel(_kernelSize, _sigma);

    /// <inheritdoc />
    protected override double Factor => _factor ??= CalculateFactor(Kernel);

    /// <summary>
    /// Initializes a new <see cref="GaussianBlurFilter"/> with default kernel size (5) and sigma (1.4).
    /// </summary>
    public GaussianBlurFilter()
    {
        _kernel1D = GenerateGaussianKernel1D(_kernelSize, _sigma);
    }

    /// <summary>
    /// Initializes a new <see cref="GaussianBlurFilter"/> with the specified kernel size, sigma, and border mode.
    /// </summary>
    /// <param name="kernelSize">Odd kernel dimension in the range [3, 63] (even values are rounded up).</param>
    /// <param name="sigma">Gaussian standard deviation in the range [0.1, 10.0]. Defaults to 1.4.</param>
    /// <param name="borderMode">The border handling mode for out-of-bounds pixels. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    public GaussianBlurFilter(int kernelSize, double sigma = 1.4, BorderMode borderMode = BorderMode.Clamp)
        : base(borderMode)
    {
        _kernelSize = NormalizeKernelSize(kernelSize);
        _sigma = NormalizeSigma(sigma);
        _kernel1D = GenerateGaussianKernel1D(_kernelSize, _sigma);
    }

    /// <summary>
    /// Creates a <see cref="GaussianBlurFilter"/> with a kernel size automatically computed from <paramref name="sigma"/>
    /// using <c>2 * ceil(3 * sigma) + 1</c>, clamped to [3, 63].
    /// </summary>
    /// <param name="sigma">Gaussian standard deviation in the range [0.1, 10.0].</param>
    /// <param name="borderMode">The border handling mode for out-of-bounds pixels. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>A configured <see cref="GaussianBlurFilter"/> instance.</returns>
    public static GaussianBlurFilter FromSigma(double sigma, BorderMode borderMode = BorderMode.Clamp)
    {
        double normalizedSigma = NormalizeSigma(sigma);
        int kernelSize = NormalizeKernelSize(2 * (int)Math.Ceiling(3.0 * normalizedSigma) + 1);
        return new GaussianBlurFilter(kernelSize, normalizedSigma, borderMode);
    }

    /// <inheritdoc />
    public override void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySeparableGaussianBlur(buffer, _kernel1D, BorderMode);
    }

    internal static int NormalizeKernelSize(int value)
    {
        int odd = value % 2 == 0 ? value + 1 : value;
        return Math.Clamp(odd, 3, 63);
    }

    internal static double NormalizeSigma(double value) =>
        double.IsNaN(value) ? 1.4 : Math.Clamp(value, 0.1, 10.0);

    private void RegenerateKernel()
    {
        _kernel = null;
        _factor = null;
        _kernel1D = GenerateGaussianKernel1D(_kernelSize, _sigma);
    }

    [SkipLocalsInit]
    internal static float[] GenerateGaussianKernel1D(int size, double sigma)
    {
        const int MaxStackSize = 128;
        double[]? rented = size > MaxStackSize ? ArrayPool<double>.Shared.Rent(size) : null;
        Span<double> raw = rented is not null ? rented.AsSpan(0, size) : stackalloc double[size];
        try
        {
            int center = size / 2;
            double invTwoSigma2 = 1.0 / (2.0 * sigma * sigma);
            double sum = 0.0;

            for (int i = 0; i < center; i++)
            {
                int d = i - center;
                double v = Math.Exp(-(d * d) * invTwoSigma2);
                raw[i] = v;
                raw[size - 1 - i] = v;
                sum += 2.0 * v;
            }

            raw[center] = 1.0;
            sum += 1.0;

            double invSum = sum > 0.0 ? 1.0 / sum : 1.0;
            var result = new float[size];
            for (int i = 0; i < size; i++)
                result[i] = (float)(raw[i] * invSum);

            return result;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<double>.Shared.Return(rented);
        }
    }

    private static double[,] GenerateGaussianKernel(int size, double sigma)
    {
        var kernel = new double[size, size];
        int center = size / 2;
        double sigma2 = sigma * sigma;
        double normalizationFactor = 1.0 / (2.0 * Math.PI * sigma2);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int dx = x - center;
                int dy = y - center;
                kernel[y, x] = normalizationFactor * Math.Exp(-(dx * dx + dy * dy) / (2.0 * sigma2));
            }
        }

        return kernel;
    }

    private static double CalculateFactor(double[,] kernel)
    {
        double sum = 0.0;
        int size = kernel.GetLength(0);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
                sum += kernel[y, x];
        }

        return sum > 0.0 ? 1.0 / sum : 1.0;
    }
}
