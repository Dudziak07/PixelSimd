using BenchmarkDotNet.Attributes;
using PixelSimd.Filters;
using PixelSimd.Filters.Convolution;

namespace PixelSimd.Benchmarks;

[MemoryDiagnoser]
public abstract class FilterBenchmarksBase
{
    private ImageBuffer _buffer = null!;
    private PixelData[]? _sourcePixels;

    private readonly GrayscaleFilter _grayscale = new();
    private readonly NegativeFilter _negative = new();
    private readonly SepiaFilter _sepia = new();
    private readonly ChannelFilter _channelR = new() { SelectedChannel = ChannelSelector.R };
    private readonly SwapChannelsFilter _swapRb = new() { SelectedMode = SwapMode.RB };
    private readonly BrightnessContrastFilter _brightnessContrast = new() { Brightness = 25, Contrast = 1.35 };
    private readonly GammaFilter _gamma = new(2.2);
    private readonly BinaryFilter _binaryManual = new() { SelectedMethod = BinarizationMethod.Manual, ManualThreshold = 128 };
    private readonly BinaryFilter _binaryOtsu = new() { SelectedMethod = BinarizationMethod.Otsu };
    private readonly BoxBlurFilter _boxBlur = new();
    private readonly GaussianBlurFilter _gaussian5 = new() { KernelSize = 5, Sigma = 1.4 };
    private readonly GaussianBlurFilter _gaussian15 = new() { KernelSize = 15, Sigma = 4.0 };
    private readonly GaussianBlurFilter _gaussian47 = GaussianBlurFilter.FromSigma(7.5);
    private readonly GaussianNoiseFilter _gaussianNoise = new(0.05, seed: 42);
    private readonly GaussianNoiseFilter _gaussianNoiseMono = new(0.05, seed: 42, monochrome: true);
    private readonly EdgeDetectionFilter _edgeDetection = new();
    private readonly SharpenFilter _sharpen = new();
    private readonly SobelEdgeFilter _sobelEdge = new();
    private readonly UnsharpMaskFilter _unsharpMask = new(1.4, 1.5, threshold: 0);
    private readonly MedianFilter _median3 = new(3);
    private readonly MedianFilter _median7 = new(7);
    private readonly BilateralFilter _bilateral5 = new(5, 1.5, 35.0);
    private readonly BilateralFilter _bilateral7 = new(7, 2.0, 35.0);
    private readonly FisheyeFilter _fisheye = new(1.0);
    private readonly FlipFilter _flipHorizontal = new(FlipMode.Horizontal);
    private readonly FlipFilter _flipVertical = new(FlipMode.Vertical);
    private readonly FlipFilter _flipBoth = new(FlipMode.Both);
    private readonly AsciiConverter _asciiSimple = new() { AsciiMode = AsciiMode.Simple, BlockSize = 4 };
    private readonly AsciiConverter _asciiFull = new() { AsciiMode = AsciiMode.Full, BlockSize = 4 };

    protected void InitializeBuffers(int width, int height, bool keepSourceCopy = true)
    {
        _buffer = BenchmarkImageData.CreateRealisticBuffer(width, height);
        _sourcePixels = keepSourceCopy ? (PixelData[])_buffer.Pixels.Clone() : null;
    }

    [GlobalCleanup]
    public void CleanupBuffers()
    {
        _buffer = null!;
        _sourcePixels = null;
    }

    [IterationSetup(Target = nameof(BinaryOtsu))]
    public void ResetPixelsForOtsu()
    {
        if (_sourcePixels is not null)
        {
            Array.Copy(_sourcePixels, _buffer.Pixels, _sourcePixels.Length);
        }
    }

    [Benchmark]
    public void Grayscale() => _grayscale.Apply(_buffer);

    [Benchmark]
    public void Negative() => _negative.Apply(_buffer);

    [Benchmark]
    public void Sepia() => _sepia.Apply(_buffer);

    [Benchmark]
    public void ChannelR() => _channelR.Apply(_buffer);

    [Benchmark]
    public void SwapRB() => _swapRb.Apply(_buffer);

    [Benchmark]
    public void BrightnessContrast() => _brightnessContrast.Apply(_buffer);

    [Benchmark]
    public void Gamma() => _gamma.Apply(_buffer);

    [Benchmark]
    public void BinaryManual() => _binaryManual.Apply(_buffer);

    [Benchmark]
    public void BinaryOtsu() => _binaryOtsu.Apply(_buffer);

    [Benchmark]
    public void BoxBlur3x3() => _boxBlur.Apply(_buffer);

    [Benchmark]
    public void GaussianBlur5x5() => _gaussian5.Apply(_buffer);

    [Benchmark]
    public void GaussianBlur15x15() => _gaussian15.Apply(_buffer);

    [Benchmark]
    public void GaussianBlur47x47() => _gaussian47.Apply(_buffer);

    [Benchmark]
    public void GaussianNoise() => _gaussianNoise.Apply(_buffer);

    [Benchmark]
    public void GaussianNoiseMono() => _gaussianNoiseMono.Apply(_buffer);

    [Benchmark]
    public void EdgeDetection3x3() => _edgeDetection.Apply(_buffer);

    [Benchmark]
    public void Sharpen3x3() => _sharpen.Apply(_buffer);

    [Benchmark]
    public void SobelEdge3x3() => _sobelEdge.Apply(_buffer);

    [Benchmark]
    public void UnsharpMask() => _unsharpMask.Apply(_buffer);

    [Benchmark]
    public void Median3x3() => _median3.Apply(_buffer);

    [Benchmark]
    public void Median7x7() => _median7.Apply(_buffer);

    [Benchmark]
    public void Bilateral5x5() => _bilateral5.Apply(_buffer);

    [Benchmark]
    public void Bilateral7x7() => _bilateral7.Apply(_buffer);

    [Benchmark]
    public void Fisheye() => _fisheye.Apply(_buffer);

    [Benchmark]
    public void FlipHorizontal() => _flipHorizontal.Apply(_buffer);

    [Benchmark]
    public void FlipVertical() => _flipVertical.Apply(_buffer);

    [Benchmark]
    public void FlipBoth() => _flipBoth.Apply(_buffer);

    [Benchmark]
    public ImageBuffer Rotate90() => ImageTransformer.Rotate90(_buffer);

    [Benchmark]
    public ImageBuffer Transpose() => ImageTransformer.Transpose(_buffer);

    [Benchmark]
    public ImageBuffer RotateBilinear35() => ImageTransformer.Rotate(_buffer, 35.0, ResizeMode.Bilinear);

    [Benchmark]
    public ImageBuffer RotateBicubic35() => ImageTransformer.Rotate(_buffer, 35.0, ResizeMode.Bicubic);

    [Benchmark]
    public ImageBuffer ShearBilinear() => ImageTransformer.Shear(_buffer, 15.0, 0.0, ResizeMode.Bilinear);

    [Benchmark]
    public ImageBuffer ResizeTo320() => ImageResizer.Resize(_buffer, 320);

    [Benchmark]
    public ImageBuffer ResizeBilinearTo320() => ImageResizer.Resize(_buffer, 320, ResizeMode.Bilinear);

    [Benchmark]
    public ImageBuffer ResizeBicubicTo320() => ImageResizer.Resize(_buffer, 320, ResizeMode.Bicubic);

    [Benchmark]
    public ImageBuffer ResizeAreaTo320() => ImageResizer.Resize(_buffer, 320, ResizeMode.Area);

    [Benchmark]
    public string AsciiSimple() => _asciiSimple.Convert(_buffer);

    [Benchmark]
    public string AsciiFull() => _asciiFull.Convert(_buffer);
}
