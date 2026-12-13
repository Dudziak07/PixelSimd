# PixelSimd

[![NuGet](https://img.shields.io/nuget/v/PixelSimd?style=flat-square&logo=nuget)](https://www.nuget.org/packages/PixelSimd)
[![Downloads](https://img.shields.io/nuget/dt/PixelSimd?style=flat-square&logo=nuget)](https://www.nuget.org/packages/PixelSimd)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![CI](https://img.shields.io/github/actions/workflow/status/Dudziak07/PixelSimd/ci.yml?branch=main&style=flat-square&logo=github&label=CI)](https://github.com/Dudziak07/PixelSimd/actions/workflows/ci.yml)
[![Publish](https://img.shields.io/github/actions/workflow/status/Dudziak07/PixelSimd/publish.yml?style=flat-square&label=Publish)](https://github.com/Dudziak07/PixelSimd/actions/workflows/publish.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat-square)](https://github.com/Dudziak07/PixelSimd/blob/main/LICENSE)
[![Author](https://img.shields.io/badge/Author-Filip%20Dudziec-purple?style=flat-square&logo=github)](https://github.com/Dudziak07)

Zero-allocation, SIMD-accelerated (`AVX-512` / `AVX2` / `Vector128`) pure .NET image processing library supporting `.NET 8`, `.NET 9`, `.NET 10`, and `.NET 11`.

## Installation

```bash
dotnet add package PixelSimd
```

## Overview

- **Zero external native dependencies** — 100% pure managed C# built on `System.Runtime.Intrinsics` (`Vector512` / `Avx512BW`, `Vector256` / `Avx2`, `Vector128`) with portable scalar fallbacks.
- **Zero LOH allocations** — uses `ImageBuffer.CreateUninitialized`, `ArrayPool<T>.Shared` ring buffers, strip tiling, and parallel row/slice processing over `Span<PixelData>`.
- **Multi-targeted for .NET 8–11** — ships optimized `net8.0`, `net9.0`, `net10.0`, and `net11.0` assemblies (leveraging `.NET 9+` APIs such as `System.Threading.Lock` and `params ReadOnlySpan<IFilter>` where available).
- **Trimmable & NativeAOT-ready** — `IsTrimmable` and `IsAotCompatible` enabled, deterministic builds with `.snupkg` symbols and full XML documentation.

## Quickstart

```csharp
using PixelSimd;

// Allocate an uninitialized RGBA buffer (avoids zero-fill overhead when writing every pixel)
var buffer = ImageBuffer.CreateUninitialized(1920, 1080);

Span<PixelData> pixels = buffer.AsSpan();
for (int i = 0; i < pixels.Length; i++)
    pixels[i] = new PixelData((byte)(i & 0xFF), (byte)((i >> 4) & 0xFF), 128, 255);

// Fluent in-place filter pipeline
buffer.Grayscale()
      .GaussianBlur(kernelSize: 5, sigma: 1.4)
      .UnsharpMask(sigma: 1.4, amount: 1.0, threshold: 4);

// Resize and convert to ASCII art
ImageBuffer thumbnail = buffer.Resize(160, ResizeMode.Area);
string ascii = thumbnail.ToAscii(AsciiMode.Simple, blockSize: 2);
```

## Zero-Allocation `Span<PixelData>` Operations

`PixelOperations` exposes low-level SIMD primitives that operate directly on `Span<PixelData>` and `ReadOnlySpan<PixelData>` without intermediate allocations:

```csharp
using PixelSimd;

Span<PixelData> pixels = buffer.AsSpan();

// In-place SIMD point transform
PixelOperations.ApplyGrayscale(pixels);

// 256-entry lookup table transform (preserves alpha)
Span<byte> lut = stackalloc byte[256];
for (int i = 0; i < 256; i++)
    lut[i] = (byte)Math.Min(255, (int)(i * 1.1));
PixelOperations.ApplyLut(pixels, lut);

// Accumulate a 256-bin Rec. 601 luminance histogram into a stack buffer
Span<int> histogram = stackalloc int[256];
histogram.Clear();
PixelOperations.AccumulateHistogram(pixels, histogram);
```

## Included Filters, Resizers & Converters

> For exact equations, fixed-point coefficients, rounding rules, boundary handling, and academic citations, see the [Mathematical & Algorithmic Reference](https://github.com/Dudziak07/PixelSimd/blob/main/docs/MATHEMATICS.md).

### Point, LUT, Noise & Distortion Filters (`PixelSimd.Filters`)

| Filter / Method | Fluent Extension | Parameters & Defaults | Description |
| --- | --- | --- | --- |
| `NegativeFilter` | `.Negative()` | — | Inverts R, G, B (`255 - c`); preserves alpha. |
| `GrayscaleFilter` | `.Grayscale()` | — | ITU-R BT.601 luminance (`0.299R + 0.587G + 0.114B`, Q15 SIMD); preserves alpha. |
| `SepiaFilter` | `.Sepia()` | — | W3C/Microsoft sepia color matrix in Q15 fixed-point; preserves alpha. |
| `ChannelFilter` | `.FilterChannel(...)` | `SelectedChannel = ChannelSelector.R` (`R`, `G`, `B`) | Isolates a single RGB channel via bitwise mask; preserves alpha. |
| `SwapChannelsFilter` | `.SwapChannels(...)` | `SelectedMode = SwapMode.RB` (`RB`, `RG`, `GB`) | Swaps a pair of RGB channels via SIMD byte shuffle; preserves alpha. |
| `BrightnessContrastFilter` | `.BrightnessContrast(...)` | `Brightness = 0` (`[-255, 255]`), `Contrast = 1.0` (`[0.0, 3.0]`) | 256-entry LUT transform `(i - 128) * Contrast + 128 + Brightness`. |
| `GammaFilter` | `.Gamma(...)` | `Gamma = 1.0` (`[0.01, 10.0]`) | 256-entry LUT power-law gamma correction `255 * (i / 255)^(1 / Gamma)`; preserves alpha. |
| `BinaryFilter` | `.Binarize(...)` | `SelectedMethod = Manual` (fluent: `Otsu`), `ManualThreshold = 128` (`[0, 255]`), `PercentBlack = 0.5` (`[0.0, 1.0]`) | Thresholding via `Manual`, `PercentBlack` (p-tile), `MeanIterative` (ISODATA), or `Otsu`. |
| `GaussianNoiseFilter` | `.GaussianNoise(...)` | `Sigma = 0.05` (`[0.0, 1.0]`), `Seed = 0`, `Monochrome = false` | Deterministic thread-count-independent AWGN (`xoshiro128+` / `xoroshiro128++` + Box-Muller). |
| `FisheyeFilter` | `.Fisheye(...)` | `Strength = 1.0` | Radial power-law barrel/pincushion warp; fills outside unit disk with opaque black. |
| `FlipFilter` | `.Flip(...)`, `.FlipHorizontal()`, `.FlipVertical()` | `Mode = FlipMode.Horizontal` (`Horizontal`, `Vertical`, `Both`) | In-place SIMD mirroring via `Vector512`/`Vector256`/`Vector128` shuffle and register row swaps; preserves alpha. |

### Convolution & Rank Filters (`PixelSimd.Filters.Convolution`, `PixelSimd.Filters`)

All convolution filters, `MedianFilter`, and `BilateralFilter` preserve alpha and accept an optional `BorderMode` (`Clamp`, `Reflect`, or `Preserve`):
- **`BorderMode.Clamp`** (default for `BoxBlurFilter`, `GaussianBlurFilter`, `SharpenFilter`, `UnsharpMaskFilter`, `MedianFilter`, `BilateralFilter`, and `ConvolutionFilterBase`) — clamps out-of-bounds coordinates to the nearest edge pixel (`a | a b c d | d`).
- **`BorderMode.Reflect`** (default for `EdgeDetectionFilter` and `SobelEdgeFilter`) — reflects out-of-bounds coordinates around the edge pixel without duplicating it (`c b | a b c d | c b`).
- **`BorderMode.Preserve`** — leaves the outer `radius = KernelSize / 2` border pixels unchanged (no-op if `Width < KernelSize` or `Height < KernelSize`).

| Filter / Method | Fluent Extension | Parameters & Defaults | Description |
| --- | --- | --- | --- |
| `BoxBlurFilter` | `.BoxBlur(...)` | Fixed `3x3`, `BorderMode = Clamp` | Normalized 3x3 box blur using exact integer division (`(sum * 7282) >> 16`). |
| `GaussianBlurFilter` | `.GaussianBlur(...)` | `KernelSize = 5` (odd `[3, 63]`), `Sigma = 1.4` (`[0.1, 10.0]`), `FromSigma(...)`, `BorderMode = Clamp` | Separable 1D Gaussian blur in `float32` SIMD. |
| `EdgeDetectionFilter` | `.EdgeDetection(...)` | Fixed `3x3`, `BorderMode = Reflect` | 8-connected Laplacian edge detector (`min(255, |9 * center - sum_3x3|)`). |
| `SharpenFilter` | `.Sharpen(...)` | Fixed `3x3`, `BorderMode = Clamp` | 4-connected Laplacian sharpening (`5 * center - (N + S + E + W)`). |
| `SobelEdgeFilter` | `.SobelEdge(...)` | Fixed `3x3`, `BorderMode = Reflect` | Sobel gradient magnitude `sqrt(Gx^2 + Gy^2)` on Rec. 601 luminance. |
| `UnsharpMaskFilter` | `.UnsharpMask(...)` | `Sigma = 1.4` (`[0.1, 10.0]`), `Amount = 1.0` (`[0.0, 5.0]`), `Threshold = 0` (`[0, 255]`), `KernelSize = 11` (odd `[3, 63]`), `BorderMode = Clamp` | Fused single-pass Gaussian blur + thresholded detail boost (`orig + Amount * diff`). |
| `MedianFilter` | `.Median(...)` | `KernelSize = 3` (odd `[3, 31]`), `BorderMode = Clamp` | 19-comparator SIMD sorting network (`3x3`); Perreault-Hebert O(1) CTMF (`5x5`–`31x31`). |
| `BilateralFilter` | `.Bilateral(...)` | `KernelSize = 5` (odd `[3, 31]`), `SigmaSpace = 1.5`, `SigmaRange = 35.0`, `FromSigmas(...)`, `BorderMode = Clamp` | Edge-preserving Tomasi-Manduchi bilateral denoising using spatial Gaussian `w_s = exp(-(dx^2 + dy^2) / (2 * sigma_s^2))` and joint mean L1 RGB range weight `w_r = exp(-d^2 / (2 * sigma_r^2))` (`d = (|dR| + |dG| + |dB|) / 3`). |

> `ConvolutionFilterBase` is also public for implementing custom `KxK` convolution kernels with configurable `BorderMode`.

### Geometric Transforms, Resizer & Text Converter (`PixelSimd`)

| Type / Method | Fluent Extension | Modes & Parameters | Description |
| --- | --- | --- | --- |
| `ImageTransformer.Flip` | — *(in-place via `.Flip(...)`)* | `FlipMode`: `Horizontal`, `Vertical`, `Both` | Out-of-place single-pass SIMD copy mirrored along the selected axis or axes. |
| `ImageTransformer.Rotate90` / `180` / `270` | `.Rotate90()` / `.Rotate180()` / `.Rotate270()` | Lossless orthogonal angles | Cache-blocked `16x16` tiled `Avx2` 8×8 / `Sse2` 4×4 rotations (`180°` uses SIMD element reversal). |
| `ImageTransformer.Transpose` / `AntiTranspose` | `.Transpose()` / `.AntiTranspose()` | Main & anti-diagonal reflections | Cache-blocked `16x16` tiled `Avx2` 8×8 / `Sse2` 4×4 diagonal transposes. |
| `ImageTransformer.Rotate` | `.Rotate(...)` | `angleDegrees`, `ResizeMode` (`Area` → `Bilinear`), `expand = true`, `background = default` | Clockwise center rotation with 90°-multiple fast-paths, scanline clipping, and RGBA resampling. |
| `ImageTransformer.Shear` | `.Shear(...)` | `angleXDegrees`, `angleYDegrees` in `(-89, 89)`, `ResizeMode`, `expand = true`, `background = default` | Centered 2D horizontal/vertical shear with optional bounding-box expansion. |
| `ImageTransformer.TransformAffine` | `.TransformAffine(...)` | `Matrix3x2 matrix`, optional `outputWidth`/`outputHeight`, `ResizeMode`, `background = default` | General forward `dst = src * matrix` transform via matrix inversion and RGBA resampling. |
| `ImageResizer` | `.Resize(...)` | `ResizeMode`: `NearestNeighbor`, `Bilinear`, `Bicubic` (Catmull-Rom `a = -0.5`), `Area` | Zero-LOH strip-tiled resampling across all 4 RGBA channels with edge clamping. |
| `AsciiConverter` | `.ToAscii(...)` | `AsciiMode`: `Binary` (2), `Simple` (10), `Full` (66); `BlockSize = 2`, `Invert = false`, `FontAspectRatio = 0.47` (`[0.1, 4.0]`) | SIMD full-cell Rec. 601 block averaging with pooled `char[]` buffers. |

## Multi-Targeting

`PixelSimd` targets `net8.0;net9.0;net10.0;net11.0`:
- `net8.0` — baseline LTS target with full `Vector512` / `Vector256` / `Vector128` SIMD support.
- `net9.0`, `net10.0`, `net11.0` — leverages newer runtime primitives (such as `System.Threading.Lock` and `params ReadOnlySpan<IFilter>` overloads) alongside TFM-specific JIT optimizations.

## Benchmarks

The BenchmarkDotNet suite lives in `benchmarks/PixelSimd.Benchmarks`:

```bash
dotnet run -c Release -f net10.0 --project benchmarks/PixelSimd.Benchmarks -- --filter *QuickBenchmarks*
```

Measured on `AMD Ryzen AI 9 HX PRO 370` (12C/24T), `96 GB DDR5-5600`, Windows 11, `.NET 10.0.15` (`X64 RyuJIT x86-64-v4`, `AVX-512`), BenchmarkDotNet `v0.15.8` (8 iterations). See the [Full Benchmark Suite Report](https://github.com/Dudziak07/PixelSimd/blob/main/docs/BENCHMARKS.md) for all 6 suites (`PhotoScientific`, `StandardFormats`, `Portrait`, `PowerOfTwo`, and `ExtremeScale` up to `16K`).

| Filter / Operation | `64×64` | `640×480` | `1920×1080` | ~FPS (1080p) | `3840×2160` | ~FPS (4K) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 97.01 ns | 9.84 µs | 39.96 µs | 25,025 | 835.37 µs | 1,197 |
| `ChannelR` | 96.84 ns | 9.94 µs | 39.56 µs | 25,275 | 849.49 µs | 1,177 |
| `SwapRB` | 101.60 ns | 9.95 µs | 41.53 µs | 24,080 | 1.33 ms | 750 |
| `BrightnessContrast` | 199.19 ns | 10.52 µs | 47.99 µs | 20,836 | 1.43 ms | 697 |
| `Gamma` | 206.50 ns | 10.42 µs | 40.43 µs | 24,736 | 854.01 µs | 1,171 |
| `Grayscale` | 352.96 ns | 13.88 µs | 67.16 µs | 14,890 | 831.83 µs | 1,202 |
| `BinaryManual` | 423.42 ns | 16.21 µs | 79.99 µs | 12,502 | 1.19 ms | 840 |
| `Sepia` | 828.85 ns | 27.69 µs | 141.83 µs | 7,051 | 864.65 µs | 1,157 |
| `BinaryOtsu` | 11.31 µs | 213.83 µs | 736.19 µs | 1,358 | 2.02 ms | 495 |
| `GaussianNoiseMono` | 6.57 µs | 103.36 µs | 549.98 µs | 1,818 | 2.07 ms | 482 |
| `GaussianNoise` | 11.53 µs | 198.03 µs | 1.10 ms | 907 | 4.27 ms | 234 |
| `BoxBlur3x3` | 1.55 µs | 35.73 µs | 243.96 µs | 4,099 | 1.98 ms | 506 |
| `Sharpen3x3` | 1.49 µs | 38.97 µs | 239.99 µs | 4,167 | 1.05 ms | 956 |
| `EdgeDetection3x3` | 2.09 µs | 42.10 µs | 270.20 µs | 3,701 | 1.14 ms | 877 |
| `SobelEdge3x3` | 6.17 µs | 144.28 µs | 607.12 µs | 1,647 | 2.19 ms | 457 |
| `GaussianBlur5x5` | 4.82 µs | 189.91 µs | 875.50 µs | 1,142 | 3.38 ms | 296 |
| `GaussianBlur15x15` | 10.53 µs | 450.16 µs | 2.37 ms | 422 | 8.30 ms | 120 |
| `GaussianBlur47x47` | 8.18 µs | 1.56 ms | 8.29 ms | 121 | 25.24 ms | 39.6 |
| `UnsharpMask` | 10.97 µs | 359.67 µs | 1.84 ms | 542 | 6.86 ms | 146 |
| `Median3x3` | 8.16 µs | 100.75 µs | 304.05 µs | 3,289 | 1.05 ms | 952 |
| `Median7x7` | 128.52 µs | 3.29 ms | 16.01 ms | 62.4 | 57.86 ms | 17.3 |
| `Bilateral5x5` | 35.01 µs | 504.83 µs | 2.61 ms | 383 | 9.95 ms | 100 |
| `Bilateral7x7` | 64.60 µs | 858.47 µs | 4.81 ms | 208 | 18.62 ms | 53.7 |
| `Fisheye` | 16.23 µs | 256.53 µs | 959.62 µs | 1,042 | 4.01 ms | 249 |
| `FlipHorizontal` | 179.70 ns | 11.78 µs | 41.71 µs | 23,974 | 855.79 µs | 1,169 |
| `FlipVertical` | 127.80 ns | 12.60 µs | 40.54 µs | 24,665 | 861.15 µs | 1,161 |
| `FlipBoth` | 144.00 ns | 10.83 µs | 40.13 µs | 24,917 | 642.23 µs | 1,557 |
| `Rotate90` | 748.80 ns | 179.62 µs | 1.34 ms | 748 | 2.70 ms | 370 |
| `Transpose` | 1.09 µs | 173.43 µs | 1.35 ms | 742 | 2.88 ms | 347 |
| `RotateBilinear35` | 34.74 µs | 566.17 µs | 2.53 ms | 395 | 11.53 ms | 86.7 |
| `RotateBicubic35` | 63.73 µs | 784.51 µs | 4.06 ms | 246 | 17.29 ms | 57.8 |
| `ShearBilinear` | 32.55 µs | 470.04 µs | 2.49 ms | 401 | 8.87 ms | 113 |
| `ResizeTo320` | 107.21 µs | 50.05 µs | 48.86 µs | 20,467 | 43.05 µs | 23,230 |
| `ResizeBilinearTo320` | 116.56 µs | 158.73 µs | 115.78 µs | 8,637 | 101.22 µs | 9,880 |
| `ResizeBicubicTo320` | 159.81 µs | 488.53 µs | 465.44 µs | 2,148 | 333.50 µs | 2,998 |
| `ResizeAreaTo320` | 149.29 µs | 418.70 µs | 1.34 ms | 744 | 3.83 ms | 261 |
| `AsciiSimple` | 845.16 ns | 76.95 µs | 239.32 µs | 4,178 | 786.63 µs | 1,271 |
| `AsciiFull` | 910.98 ns | 75.78 µs | 231.07 µs | 4,328 | 793.36 µs | 1,260 |

## Contributing, Security & License

- [Contributing Guidelines](https://github.com/Dudziak07/PixelSimd/blob/main/CONTRIBUTING.md)
- [Changelog](https://github.com/Dudziak07/PixelSimd/blob/main/CHANGELOG.md)
- [Security Policy](https://github.com/Dudziak07/PixelSimd/blob/main/SECURITY.md)
- [MIT License](https://github.com/Dudziak07/PixelSimd/blob/main/LICENSE)
