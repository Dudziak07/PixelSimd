using System.Numerics;
using PixelSimd.Filters;
using PixelSimd.Filters.Convolution;
using PixelSimd.Internal;

namespace PixelSimd;

/// <summary>
/// Provides fluent extension methods on <see cref="ImageBuffer"/> for composing in-place filters, resizing, and ASCII conversion pipelines.
/// </summary>
public static class ImageBufferExtensions
{
    /// <summary>
    /// Applies <paramref name="filter"/> to <paramref name="buffer"/> in place and returns the same buffer for fluent chaining.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="filter">The filter to apply.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Apply(this ImageBuffer buffer, IFilter filter)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(filter);

        filter.Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies a sequence of filters in order to <paramref name="buffer"/> in place and returns the same buffer for fluent chaining.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="filters">The ordered sequence of filters to apply.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
#if NET9_0_OR_GREATER
    public static ImageBuffer Apply(this ImageBuffer buffer, params ReadOnlySpan<IFilter> filters)
#else
    public static ImageBuffer Apply(this ImageBuffer buffer, params IFilter[] filters)
#endif
    {
        ArgumentNullException.ThrowIfNull(buffer);
#if !NET9_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(filters);
#endif

        for (int i = 0; i < filters.Length; i++)
        {
            IFilter filter = filters[i];
            ArgumentNullException.ThrowIfNull(filter);
            filter.Apply(buffer);
        }

        return buffer;
    }

    /// <summary>
    /// Inverts the R, G, and B channels of <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Negative(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplyNegative(slice));
        return buffer;
    }

    /// <summary>
    /// Converts <paramref name="buffer"/> to Rec. 601 grayscale in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Grayscale(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplyGrayscale(slice));
        return buffer;
    }

    /// <summary>
    /// Applies a sepia tone color matrix to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Sepia(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, static slice =>
            PixelOperations.ApplySepia(slice));
        return buffer;
    }

    /// <summary>
    /// Isolates a single RGB color channel in <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="channel">The RGB channel to preserve.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer FilterChannel(this ImageBuffer buffer, ChannelSelector channel)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        uint mask = PixelOperations.GetChannelMask(channel);
        if (mask != 0u)
        {
            PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, mask, static (slice, state) =>
                PixelOperations.ApplyAndMask(slice, state));
        }

        return buffer;
    }

    /// <summary>
    /// Swaps a pair of RGB color channels in <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="mode">The channel pair to swap.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer SwapChannels(this ImageBuffer buffer, SwapMode mode)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        uint pattern = PixelOperations.GetSwapPattern(mode);
        if (pattern != 0u)
        {
            PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, pattern, static (slice, state) =>
                PixelOperations.ShuffleChannels(slice, state));
        }

        return buffer;
    }

    /// <summary>
    /// Adjusts brightness and contrast of <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="brightness">Brightness offset, clamped to [-255, 255]. Defaults to 0.</param>
    /// <param name="contrast">Contrast multiplier, clamped to [0.0, 3.0] (NaN maps to 1.0). Defaults to 1.0.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer BrightnessContrast(this ImageBuffer buffer, int brightness = 0, double contrast = 1.0)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new BrightnessContrastFilter(brightness, contrast).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies gamma correction to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="gamma">Gamma exponent, clamped to [0.01, 10.0] (NaN maps to 1.0). Defaults to 1.0.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Gamma(this ImageBuffer buffer, double gamma = 1.0)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new GammaFilter(gamma).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Binarizes <paramref name="buffer"/> in place using the specified thresholding method while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="method">The thresholding algorithm to apply. Defaults to <see cref="BinarizationMethod.Otsu"/>.</param>
    /// <param name="manualThreshold">Manual luminance threshold in [0, 255] when <paramref name="method"/> is <see cref="BinarizationMethod.Manual"/>. Defaults to 128.</param>
    /// <param name="percentBlack">Target fraction of black pixels in [0.0, 1.0] when <paramref name="method"/> is <see cref="BinarizationMethod.PercentBlack"/>. Defaults to 0.5.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Binarize(
        this ImageBuffer buffer,
        BinarizationMethod method = BinarizationMethod.Otsu,
        int manualThreshold = 128,
        double percentBlack = 0.5)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        var filter = new BinaryFilter
        {
            SelectedMethod = method,
            ManualThreshold = manualThreshold,
            PercentBlack = percentBlack
        };
        filter.Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies a radial fisheye distortion effect to <paramref name="buffer"/> in place.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="strength">Radial distortion strength (positive for barrel, negative for pincushion). Defaults to 1.0.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Fisheye(this ImageBuffer buffer, double strength = 1.0)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new FisheyeFilter(strength).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies deterministic additive white Gaussian noise (AWGN) to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="sigma">Normalized noise standard deviation in [0.0, 1.0]. Defaults to 0.05.</param>
    /// <param name="seed">Deterministic PRNG seed. Defaults to 0.</param>
    /// <param name="monochrome">If <see langword="true"/>, adds identical noise to R, G, and B channels. Defaults to <see langword="false"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer GaussianNoise(
        this ImageBuffer buffer,
        double sigma = 0.05,
        int seed = 0,
        bool monochrome = false)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new GaussianNoiseFilter(sigma, seed, monochrome).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated 3x3 box blur filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer BoxBlur(this ImageBuffer buffer, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplyBoxBlur3x3(buffer, borderMode);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated separable Gaussian blur filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="kernelSize">Odd convolution kernel size in [3, 63] (even values are rounded up). Defaults to 5.</param>
    /// <param name="sigma">Gaussian standard deviation in [0.1, 10.0]. Defaults to 1.4.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer GaussianBlur(
        this ImageBuffer buffer,
        int kernelSize = 5,
        double sigma = 1.4,
        BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        float[] kernel1D = GaussianBlurFilter.GenerateGaussianKernel1D(
            GaussianBlurFilter.NormalizeKernelSize(kernelSize),
            GaussianBlurFilter.NormalizeSigma(sigma));
        ConvolutionSimdHelper.ApplySeparableGaussianBlur(buffer, kernel1D, borderMode);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated 3x3 Laplacian edge detection filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Reflect"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer EdgeDetection(this ImageBuffer buffer, BorderMode borderMode = BorderMode.Reflect)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplyEdgeDetection3x3(buffer, borderMode);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated 3x3 sharpen filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Sharpen(this ImageBuffer buffer, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySharpen3x3(buffer, borderMode);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated 3x3 Sobel edge detection filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Reflect"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer SobelEdge(this ImageBuffer buffer, BorderMode borderMode = BorderMode.Reflect)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ConvolutionSimdHelper.ApplySobel3x3(buffer, borderMode);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated unsharp mask filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="sigma">Gaussian standard deviation in [0.1, 10.0] (NaN maps to 1.4). Defaults to 1.4.</param>
    /// <param name="amount">Sharpening strength multiplier in [0.0, 5.0] (NaN maps to 1.0). Defaults to 1.0.</param>
    /// <param name="threshold">Minimum channel difference in [0, 255] required to apply sharpening. Defaults to 0.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer UnsharpMask(
        this ImageBuffer buffer,
        double sigma = 1.4,
        double amount = 1.0,
        int threshold = 0,
        BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new UnsharpMaskFilter(sigma, amount, threshold, borderMode).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated 2D median filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="kernelSize">Odd kernel size in [3, 31] (even values are rounded up). Defaults to 3.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Median(this ImageBuffer buffer, int kernelSize = 3, BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new MedianFilter(kernelSize, borderMode).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Applies a SIMD-accelerated edge-preserving bilateral filter to <paramref name="buffer"/> in place while preserving alpha.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="kernelSize">Odd kernel dimension in [3, 31]. Defaults to 5.</param>
    /// <param name="sigmaSpace">Finite positive spatial standard deviation in pixels. Defaults to 1.5.</param>
    /// <param name="sigmaRange">Finite positive range standard deviation in [0, 255] intensity units. Defaults to 35.0.</param>
    /// <param name="borderMode">How out-of-bounds border pixels are handled. Defaults to <see cref="BorderMode.Clamp"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Bilateral(
        this ImageBuffer buffer,
        int kernelSize = 5,
        double sigmaSpace = 1.5,
        double sigmaRange = 35.0,
        BorderMode borderMode = BorderMode.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new BilateralFilter(kernelSize, sigmaSpace, sigmaRange, borderMode).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Mirrors <paramref name="buffer"/> in place according to <paramref name="mode"/> and returns the same buffer for fluent chaining.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <param name="mode">The axis or axes along which to mirror the image. Defaults to <see cref="FlipMode.Horizontal"/>.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer Flip(this ImageBuffer buffer, FlipMode mode = FlipMode.Horizontal)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new FlipFilter(mode).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Mirrors <paramref name="buffer"/> horizontally (left-to-right) in place and returns the same buffer for fluent chaining.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer FlipHorizontal(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new FlipFilter(FlipMode.Horizontal).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Mirrors <paramref name="buffer"/> vertically (top-to-bottom) in place and returns the same buffer for fluent chaining.
    /// </summary>
    /// <param name="buffer">The image buffer to process.</param>
    /// <returns>The same <see cref="ImageBuffer"/> instance for method chaining.</returns>
    public static ImageBuffer FlipVertical(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        new FlipFilter(FlipMode.Vertical).Apply(buffer);
        return buffer;
    }

    /// <summary>
    /// Resizes <paramref name="buffer"/> to <paramref name="newWidth"/>, computing height with a 0.5 character aspect-ratio correction factor
    /// using <see cref="ResizeMode.NearestNeighbor"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(this ImageBuffer buffer, int newWidth)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageResizer.Resize(buffer, newWidth);
    }

    /// <summary>
    /// Resizes <paramref name="buffer"/> to <paramref name="newWidth"/>, computing height with a 0.5 character aspect-ratio correction factor
    /// using the specified <paramref name="mode"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="mode">The resampling algorithm to use.</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(this ImageBuffer buffer, int newWidth, ResizeMode mode)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageResizer.Resize(buffer, newWidth, mode);
    }

    /// <summary>
    /// Resizes <paramref name="buffer"/> to the specified <paramref name="newWidth"/> and <paramref name="newHeight"/>
    /// using <see cref="ResizeMode.NearestNeighbor"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="newHeight">The target height in pixels (must be at least 1).</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(this ImageBuffer buffer, int newWidth, int newHeight)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageResizer.Resize(buffer, newWidth, newHeight);
    }

    /// <summary>
    /// Resizes <paramref name="buffer"/> to the specified <paramref name="newWidth"/> and <paramref name="newHeight"/>
    /// using the specified <paramref name="mode"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="newWidth">The target width in pixels (must be at least 1).</param>
    /// <param name="newHeight">The target height in pixels (must be at least 1).</param>
    /// <param name="mode">The resampling algorithm to use.</param>
    /// <returns>A newly allocated resized <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if it has zero width or height.</returns>
    public static ImageBuffer Resize(this ImageBuffer buffer, int newWidth, int newHeight, ResizeMode mode)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageResizer.Resize(buffer, newWidth, newHeight, mode);
    }

    /// <summary>
    /// Rotates <paramref name="buffer"/> 90 degrees clockwise and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>A newly allocated rotated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Rotate90(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Rotate90(buffer);
    }

    /// <summary>
    /// Rotates <paramref name="buffer"/> 180 degrees and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>A newly allocated rotated <see cref="ImageBuffer"/> of the same dimensions, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Rotate180(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Rotate180(buffer);
    }

    /// <summary>
    /// Rotates <paramref name="buffer"/> 270 degrees clockwise (90 degrees counter-clockwise) and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>A newly allocated rotated <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Rotate270(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Rotate270(buffer);
    }

    /// <summary>
    /// Transposes <paramref name="buffer"/> across its main diagonal and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>A newly allocated transposed <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Transpose(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Transpose(buffer);
    }

    /// <summary>
    /// Transposes <paramref name="buffer"/> across its anti-diagonal and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <returns>A newly allocated anti-transposed <see cref="ImageBuffer"/> of dimensions <c>(Height, Width)</c>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer AntiTranspose(this ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.AntiTranspose(buffer);
    }

    /// <summary>
    /// Rotates <paramref name="buffer"/> clockwise by <paramref name="angleDegrees"/> around its center and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="angleDegrees">Clockwise rotation angle in degrees.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="expand">
    /// If <see langword="true"/>, expands output dimensions to bound the rotated image; if <see langword="false"/>, preserves source dimensions.
    /// Defaults to <see langword="true"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the rotated source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated rotated <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Rotate(
        this ImageBuffer buffer,
        double angleDegrees,
        ResizeMode mode = ResizeMode.Bilinear,
        bool expand = true,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Rotate(buffer, angleDegrees, mode, expand, background);
    }

    /// <summary>
    /// Shears <paramref name="buffer"/> around its center by <paramref name="angleXDegrees"/> horizontally and <paramref name="angleYDegrees"/> vertically
    /// and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="angleXDegrees">Horizontal shear angle in degrees, strictly within <c>(-89, 89)</c>.</param>
    /// <param name="angleYDegrees">Vertical shear angle in degrees, strictly within <c>(-89, 89)</c>. Defaults to <c>0.0</c>.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="expand">
    /// If <see langword="true"/>, expands output dimensions to bound the sheared image corners; if <see langword="false"/>, preserves source dimensions.
    /// Defaults to <see langword="true"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the sheared source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated sheared <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer Shear(
        this ImageBuffer buffer,
        double angleXDegrees,
        double angleYDegrees = 0.0,
        ResizeMode mode = ResizeMode.Bilinear,
        bool expand = true,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.Shear(buffer, angleXDegrees, angleYDegrees, mode, expand, background);
    }

    /// <summary>
    /// Applies a general forward 2D affine transformation <c>dst = src * matrix</c> to <paramref name="buffer"/> and returns a new <see cref="ImageBuffer"/>.
    /// </summary>
    /// <param name="buffer">The source image buffer.</param>
    /// <param name="matrix">The forward 3x2 row-vector affine matrix.</param>
    /// <param name="outputWidth">Optional destination width in pixels (must be at least 1 if specified). Defaults to <c>buffer.Width</c>.</param>
    /// <param name="outputHeight">Optional destination height in pixels (must be at least 1 if specified). Defaults to <c>buffer.Height</c>.</param>
    /// <param name="mode">
    /// The resampling algorithm to use. <see cref="ResizeMode.Area"/> is treated as <see cref="ResizeMode.Bilinear"/>.
    /// Defaults to <see cref="ResizeMode.Bilinear"/>.
    /// </param>
    /// <param name="background">Fill color for destination pixels outside the transformed source region. Defaults to transparent black.</param>
    /// <returns>A newly allocated transformed <see cref="ImageBuffer"/>, or <paramref name="buffer"/> if empty.</returns>
    public static ImageBuffer TransformAffine(
        this ImageBuffer buffer,
        Matrix3x2 matrix,
        int? outputWidth = null,
        int? outputHeight = null,
        ResizeMode mode = ResizeMode.Bilinear,
        PixelData background = default)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return ImageTransformer.TransformAffine(buffer, matrix, outputWidth, outputHeight, mode, background);
    }

    /// <summary>
    /// Converts <paramref name="buffer"/> into a multi-line ASCII art string.
    /// </summary>
    /// <param name="buffer">The image buffer to convert.</param>
    /// <param name="mode">The character ramp complexity mode. Defaults to <see cref="AsciiMode.Simple"/>.</param>
    /// <param name="blockSize">The pixel sampling step size per character. Defaults to 2.</param>
    /// <returns>A multi-line ASCII representation of <paramref name="buffer"/>.</returns>
    public static string ToAscii(this ImageBuffer buffer, AsciiMode mode = AsciiMode.Simple, int blockSize = 2)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        var converter = new AsciiConverter
        {
            AsciiMode = mode,
            BlockSize = blockSize
        };
        return converter.Convert(buffer);
    }

    /// <summary>
    /// Converts <paramref name="buffer"/> into a multi-line ASCII art string with inversion and aspect-ratio options.
    /// </summary>
    /// <param name="buffer">The image buffer to convert.</param>
    /// <param name="mode">The character ramp complexity mode.</param>
    /// <param name="blockSize">The pixel sampling step size per character.</param>
    /// <param name="invert">If <see langword="true"/>, inverts luminance for dark backgrounds.</param>
    /// <param name="fontAspectRatio">Character cell aspect-ratio correction factor. Defaults to 0.47.</param>
    /// <returns>A multi-line ASCII representation of <paramref name="buffer"/>.</returns>
    public static string ToAscii(
        this ImageBuffer buffer,
        AsciiMode mode,
        int blockSize,
        bool invert,
        double fontAspectRatio = 0.47)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        var converter = new AsciiConverter
        {
            AsciiMode = mode,
            BlockSize = blockSize,
            Invert = invert,
            FontAspectRatio = fontAspectRatio
        };
        return converter.Convert(buffer);
    }
}
