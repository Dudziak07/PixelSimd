# Changelog

All notable changes to **PixelSimd** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-11-29

Initial public release of **PixelSimd** — zero-dependency, zero-LOH-allocation, SIMD-accelerated (`AVX-512` / `AVX2` / `Vector128`) image processing library multi-targeting `.NET 8`, `.NET 9`, `.NET 10`, and `.NET 11`.

### Added
- **Core types & low-level span API**:
  - `PixelData` (4-byte sequential RGBA struct), `ImageBuffer` (`CreateUninitialized`, `Create`, `AsSpan`, `GetRowSpan`, `Clone`), `IFilter`, `IImageToTextConverter`, and fluent `ImageBufferExtensions`.
  - `PixelOperations` zero-allocation `Span<PixelData>` SIMD primitives (`ApplyNegative`, `ApplyGrayscale`, `ApplySepia`, `ApplyChannelMask`, `ApplySwapChannels`, `ApplyBinaryThreshold`, `AccumulateHistogram`, `ApplyLut`).
- **Point, LUT, Noise & Distortion Filters (`PixelSimd.Filters`)**:
  - `NegativeFilter`, `GrayscaleFilter`, `SepiaFilter`, `ChannelFilter`, `SwapChannelsFilter`, `BrightnessContrastFilter`.
  - `BinaryFilter` (`Manual`, `PercentBlack`, `MeanIterative` / ISODATA, `Otsu`).
  - `GaussianNoiseFilter` (deterministic thread-count-independent `xoshiro128+` / `xoroshiro128++` + vectorized Box–Muller AWGN, `Monochrome` mode).
  - `FisheyeFilter` (radial barrel/pincushion distortion).
- **Convolution & Rank Filters (`PixelSimd.Filters.Convolution`, `PixelSimd.Filters`)**:
  - `ConvolutionFilterBase` extensible base class.
  - `BoxBlurFilter` (3×3), `GaussianBlurFilter` (separable, `KernelSize` in `[3, 63]`, `FromSigma`), `EdgeDetectionFilter` (3×3 Laplacian), `SharpenFilter` (3×3), `SobelEdgeFilter` (3×3 gradient magnitude).
  - `UnsharpMaskFilter` (fused single-pass Gaussian blur + thresholded detail boost).
  - `MedianFilter` (19-comparator SIMD sorting network for 3×3; Perreault–Hébert $O(1)$ CTMF for 5×5–31×31).
- **Resampling & Text Conversion**:
  - `ImageResizer` (`NearestNeighbor`, `Bilinear`, `Bicubic` Catmull–Rom `a = -0.5`, `Area` box-overlap averaging) with zero-LOH strip tiling.
  - `AsciiConverter` (`Binary`, `Simple`, `Full` 66-character ramp, SIMD full-cell block averaging, `Invert`, `FontAspectRatio`).
- **Packaging & Compatibility**:
  - `IsTrimmable` and `IsAotCompatible` enabled, symbol packages (`.snupkg`), XML documentation, and CI matrix across Windows, Linux, and macOS (`net8.0`–`net11.0`).
