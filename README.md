# PixelSimd

Zero-allocation, SIMD-accelerated (`AVX-512` / `AVX2` / `Vector128`) pure .NET image processing library supporting `.NET 8`, `.NET 9`, `.NET 10`, and `.NET 11`.

## Overview

- **Zero external native dependencies** — 100% pure managed C# built on `System.Runtime.Intrinsics` (`Vector512` / `Avx512BW`, `Vector256` / `Avx2`, `Vector128`) with portable scalar fallbacks.
- **Zero LOH allocations** — uses `ImageBuffer.CreateUninitialized`, `ArrayPool<T>.Shared` ring buffers, boundary seam snapshots, and parallel row/slice processing over `Span<PixelData>`.
- **Multi-targeted for .NET 8–11** — ships optimized `net8.0`, `net9.0`, `net10.0`, and `net11.0` assemblies (using `.NET 9+` APIs such as `System.Threading.Lock` and `params ReadOnlySpan<IFilter>` where available).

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
      .GaussianBlur(5, 1.4)
      .Sharpen();

// Resize and convert to ASCII art
ImageBuffer thumbnail = buffer.Resize(160);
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

## Included Filters & Converters

### Point & LUT Filters (`PixelSimd.Filters`)
- **`NegativeFilter`** — inverts R, G, and B channels in place while preserving alpha.
- **`GrayscaleFilter`** — converts pixels to Rec. 601 grayscale in place while preserving alpha.
- **`SepiaFilter`** — applies a sepia tone color matrix while preserving alpha.
- **`ChannelFilter`** — isolates a single RGB channel (`ChannelSelector.R`, `G`, or `B`).
- **`SwapChannelsFilter`** — swaps a pair of RGB channels (`SwapMode.RB`, `RG`, or `GB`).
- **`BrightnessContrastFilter`** — adjusts brightness (`[-255, 255]`) and contrast (`[0.0, 3.0]`) via a precomputed 256-entry LUT.
- **`BinaryFilter`** — binarizes images using `BinarizationMethod.Manual`, `PercentBlack`, `MeanIterative`, or `Otsu` thresholding.
- **`GaussianNoiseFilter`** — applies deterministic, thread-count-independent additive white Gaussian noise (`Sigma` in `[0.0, 1.0]`, `Seed`, `Monochrome`) while preserving alpha.

### Distortion Filters (`PixelSimd.Filters`)
- **`FisheyeFilter`** — applies radial barrel or pincushion distortion using pooled temporary buffers.

### Convolution Filters (`PixelSimd.Filters.Convolution`)
- **`BoxBlurFilter`** — SIMD-accelerated 3x3 box blur.
- **`GaussianBlurFilter`** — SIMD-accelerated separable Gaussian blur (`KernelSize` in `[3, 63]`, `Sigma` in `[0.1, 10.0]`, plus `GaussianBlurFilter.FromSigma(sigma)`).
- **`EdgeDetectionFilter`** — SIMD-accelerated 3x3 Laplacian edge detection.
- **`SharpenFilter`** — SIMD-accelerated 3x3 sharpen filter.
- **`SobelEdgeFilter`** — SIMD-accelerated 3x3 Sobel gradient magnitude edge detection.

### Resizer & Text Converter (`PixelSimd`)
- **`ImageResizer`** — resizing with `ResizeMode.NearestNeighbor`, `Bilinear`, `Bicubic` (Catmull-Rom `a = -0.5`), and `Area` (box-area averaging), using `ArrayPool<T>.Shared`, SIMD, and uninitialized destination buffers.
- **`AsciiConverter`** — converts an `ImageBuffer` into multi-line ASCII art (`AsciiMode.Binary`, `Simple`, `Full`) using full-cell block averaging, optional `Invert` (dark mode), configurable `FontAspectRatio`, and pooled character buffers.

## Multi-Targeting

`PixelSimd` targets `net8.0;net9.0;net10.0;net11.0`:
- `net8.0` — baseline LTS target with full `Vector512` / `Vector256` / `Vector128` SIMD support.
- `net9.0`, `net10.0`, `net11.0` — leverages newer runtime primitives (such as `System.Threading.Lock` and `params ReadOnlySpan<IFilter>` overloads) alongside TFM-specific JIT optimizations.

## Benchmarks

The BenchmarkDotNet suite lives in `benchmarks/PixelSimd.Benchmarks`:

```bash
dotnet run -c Release --project benchmarks/PixelSimd.Benchmarks -- --filter *QuickBenchmarks*
```

Measured on `AMD Ryzen AI 9 HX PRO 370` (12C/24T), `96 GB DDR5-5600`, Windows 11, `.NET 10.0.15` (`X64 RyuJIT x86-64-v4`, `AVX-512`), BenchmarkDotNet `v0.15.8` (8 iterations):

| Filter / Operation | 1080p (`1920×1080`) | ~FPS (1080p) | 4K (`3840×2160`) | ~FPS (4K) |
| --- | ---: | ---: | ---: | ---: |
| `Negative` | 42.18 µs | 23,709 | 850.90 µs | 1,175 |
| `ChannelR` | 40.36 µs | 24,779 | 858.98 µs | 1,164 |
| `SwapRB` | 40.43 µs | 24,736 | 855.54 µs | 1,169 |
| `BrightnessContrast` | 44.55 µs | 22,446 | 774.17 µs | 1,292 |
| `Grayscale` | 73.38 µs | 13,628 | 823.55 µs | 1,214 |
| `BinaryManual` | 85.02 µs | 11,762 | 1.026 ms | 974 |
| `Sepia` | 149.59 µs | 6,685 | 839.64 µs | 1,191 |
| `BinaryOtsu` | 698.91 µs | 1,431 | 2.008 ms | 498 |
| `GaussianNoiseMono` | 585.67 µs | 1,707 | 2.087 ms | 479 |
| `GaussianNoise` | 1.174 ms | 852 | 4.311 ms | 232 |
| `BoxBlur3x3` | 244.91 µs | 4,083 | 1.189 ms | 841 |
| `Sharpen3x3` | 241.49 µs | 4,141 | 1.229 ms | 814 |
| `EdgeDetection3x3` | 271.24 µs | 3,687 | 1.287 ms | 777 |
| `SobelEdge3x3` | 608.04 µs | 1,645 | 2.215 ms | 451 |
| `GaussianBlur5x5` | 823.69 µs | 1,214 | 3.443 ms | 290 |
| `GaussianBlur15x15` | 2.354 ms | 425 | 8.675 ms | 115 |
| `GaussianBlur47x47` | 8.242 ms | 121 | 26.108 ms | 38 |
| `Fisheye` | 946.03 µs | 1,057 | 4.128 ms | 242 |
| `ResizeTo320` | 51.13 µs | 19,557 | 35.85 µs | 27,891 |
| `ResizeBilinearTo320` | 129.10 µs | 7,746 | 102.48 µs | 9,758 |
| `ResizeBicubicTo320` | 364.45 µs | 2,744 | 340.09 µs | 2,940 |
| `ResizeAreaTo320` | 1.336 ms | 748 | 3.845 ms | 260 |
| `AsciiSimple` | 278.19 µs | 3,595 | 823.40 µs | 1,214 |
| `AsciiFull` | 261.57 µs | 3,823 | 834.88 µs | 1,198 |
