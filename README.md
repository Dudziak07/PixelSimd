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

### Distortion Filters (`PixelSimd.Filters`)
- **`FisheyeFilter`** — applies radial barrel or pincushion distortion using pooled temporary buffers.

### Convolution Filters (`PixelSimd.Filters.Convolution`)
- **`BoxBlurFilter`** — SIMD-accelerated 3x3 box blur.
- **`GaussianBlurFilter`** — SIMD-accelerated separable Gaussian blur (`KernelSize` in `[3, 15]`, `Sigma` in `[0.1, 10.0]`).
- **`EdgeDetectionFilter`** — SIMD-accelerated 3x3 Laplacian edge detection.
- **`SharpenFilter`** — SIMD-accelerated 3x3 sharpen filter.
- **`SobelEdgeFilter`** — SIMD-accelerated 3x3 Sobel gradient magnitude edge detection.

### Resizer & Text Converter (`PixelSimd`)
- **`ImageResizer`** — nearest-neighbor resizing using `ArrayPool<int>.Shared` index maps and uninitialized destination buffers.
- **`AsciiConverter`** — converts an `ImageBuffer` into multi-line ASCII art (`AsciiMode.Binary`, `Simple`, `Full`) using pooled character buffers.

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
| `Negative` | 39.63 µs | 25,233 | 837.30 µs | 1,194 |
| `ChannelR` | 38.59 µs | 25,911 | 855.75 µs | 1,169 |
| `SwapRB` | 40.37 µs | 24,769 | 868.46 µs | 1,151 |
| `BrightnessContrast` | 46.07 µs | 21,707 | 836.82 µs | 1,195 |
| `Grayscale` | 66.05 µs | 15,141 | 736.44 µs | 1,358 |
| `BinaryManual` | 79.75 µs | 12,539 | 845.59 µs | 1,183 |
| `Sepia` | 151.92 µs | 6,583 | 867.32 µs | 1,153 |
| `BinaryOtsu` | 587.94 µs | 1,701 | 1.957 ms | 511 |
| `BoxBlur3x3` | 238.99 µs | 4,184 | 1.147 ms | 872 |
| `Sharpen3x3` | 236.40 µs | 4,230 | 1.068 ms | 936 |
| `EdgeDetection3x3` | 262.75 µs | 3,806 | 1.212 ms | 825 |
| `SobelEdge3x3` | 617.38 µs | 1,620 | 2.322 ms | 431 |
| `GaussianBlur5x5` | 952.73 µs | 1,050 | 3.863 ms | 259 |
| `GaussianBlur15x15` | 2.644 ms | 378 | 9.192 ms | 109 |
| `Fisheye` | 1.006 ms | 994 | 4.163 ms | 240 |
| `ResizeTo320` | 32.77 µs | 30,513 | 34.62 µs | 28,886 |
| `AsciiSimple` | 49.87 µs | 20,053 | 245.49 µs | 4,074 |
| `AsciiFull` | 50.88 µs | 19,655 | 249.53 µs | 4,008 |
