using System.Buffers;
using System.Runtime.CompilerServices;
using PixelSimd.Internal;

namespace PixelSimd.Filters.Convolution;

/// <summary>
/// Applies a SIMD-accelerated unsharp mask filter in place while preserving alpha.
/// </summary>
public sealed class UnsharpMaskFilter : IFilter
{
    private const int MaxStackSize = 128;

    private double _sigma = 1.4;
    private double _amount = 1.0;
    private int _threshold;
    private int _kernelSize;
    private BorderMode _borderMode = BorderMode.Clamp;
    private float[] _kernel1D;

    /// <summary>
    /// Gets or sets how out-of-bounds pixels at image borders are handled. Defaults to <see cref="BorderMode.Clamp"/>.
    /// </summary>
    public BorderMode BorderMode
    {
        get => _borderMode;
        set => _borderMode = ConvolutionSimdHelper.ValidateBorderMode(value);
    }

    /// <summary>
    /// Gets or sets the Gaussian standard deviation, clamped to [0.1, 10.0] (NaN maps to 1.4). Defaults to 1.4.
    /// Setting this property automatically updates <see cref="KernelSize"/> to <c>2 * ceil(3 * Sigma) + 1</c> clamped to [3, 63].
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
                _kernelSize = ComputeKernelSize(_sigma);
                _kernel1D = GenerateKernel1D(_kernelSize, _sigma);
            }
        }
    }

    /// <summary>
    /// Gets or sets the sharpening strength multiplier, clamped to [0.0, 5.0] (NaN maps to 1.0). Defaults to 1.0.
    /// </summary>
    public double Amount
    {
        get => _amount;
        set => _amount = NormalizeAmount(value);
    }

    /// <summary>
    /// Gets or sets the minimum channel difference in [0, 255] required to apply sharpening. Defaults to 0.
    /// </summary>
    public int Threshold
    {
        get => _threshold;
        set => _threshold = NormalizeThreshold(value);
    }

    /// <summary>
    /// Gets or sets the odd convolution kernel size, clamped to [3, 63]. Even values are rounded up to the next odd integer.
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
                _kernel1D = GenerateKernel1D(_kernelSize, _sigma);
            }
        }
    }

    /// <summary>
    /// Initializes a new <see cref="UnsharpMaskFilter"/> with default sigma (1.4), amount (1.0), and threshold (0).
    /// </summary>
    public UnsharpMaskFilter()
    {
        _kernelSize = ComputeKernelSize(_sigma);
        _kernel1D = GenerateKernel1D(_kernelSize, _sigma);
    }

    /// <summary>
    /// Initializes a new <see cref="UnsharpMaskFilter"/> with the specified sigma, amount, threshold, and border mode.
    /// </summary>
    /// <param name="sigma">Gaussian standard deviation in [0.1, 10.0] (NaN maps to 1.4).</param>
    /// <param name="amount">Sharpening strength multiplier in [0.0, 5.0] (NaN maps to 1.0). Defaults to 1.0.</param>
    /// <param name="threshold">Minimum channel difference in [0, 255] required to apply sharpening. Defaults to 0.</param>
    /// <param name="borderMode">The border handling mode for out-of-bounds pixels. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    public UnsharpMaskFilter(double sigma, double amount = 1.0, int threshold = 0, BorderMode borderMode = BorderMode.Clamp)
    {
        _sigma = NormalizeSigma(sigma);
        _amount = NormalizeAmount(amount);
        _threshold = NormalizeThreshold(threshold);
        _borderMode = ConvolutionSimdHelper.ValidateBorderMode(borderMode);
        _kernelSize = ComputeKernelSize(_sigma);
        _kernel1D = GenerateKernel1D(_kernelSize, _sigma);
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (_amount == 0.0)
            return;

        ConvolutionSimdHelper.ApplyUnsharpMask(buffer, _kernel1D, (float)_amount, _threshold, _borderMode);
    }

    internal static double NormalizeSigma(double value) =>
        double.IsNaN(value) ? 1.4 : Math.Clamp(value, 0.1, 10.0);

    internal static double NormalizeAmount(double value) =>
        double.IsNaN(value) ? 1.0 : Math.Clamp(value, 0.0, 5.0);

    internal static int NormalizeThreshold(int value) =>
        Math.Clamp(value, 0, 255);

    internal static int NormalizeKernelSize(int value)
    {
        int odd = value % 2 == 0 ? value + 1 : value;
        return Math.Clamp(odd, 3, 63);
    }

    internal static int ComputeKernelSize(double sigma) =>
        Math.Clamp(2 * (int)Math.Ceiling(3.0 * sigma) + 1, 3, 63);

    [SkipLocalsInit]
    internal static float[] GenerateKernel1D(int size, double sigma)
    {
        double[]? pooled = size > MaxStackSize ? ArrayPool<double>.Shared.Rent(size) : null;
        try
        {
            Span<double> raw = pooled is not null ? pooled.AsSpan(0, size) : stackalloc double[size];
            int center = size / 2;
            double twoSigma2 = 2.0 * sigma * sigma;

            raw[center] = 1.0;
            double sum = 1.0;

            for (int d = 1; d <= center; d++)
            {
                double v = Math.Exp(-(d * d) / twoSigma2);
                raw[center - d] = v;
                raw[center + d] = v;
                sum += 2.0 * v;
            }

            double invSum = sum > 0.0 ? 1.0 / sum : 1.0;
            var result = new float[size];
            result[center] = (float)(raw[center] * invSum);
            for (int d = 1; d <= center; d++)
            {
                float w = (float)(raw[center + d] * invSum);
                result[center - d] = w;
                result[center + d] = w;
            }

            return result;
        }
        finally
        {
            if (pooled is not null)
                ArrayPool<double>.Shared.Return(pooled);
        }
    }
}
