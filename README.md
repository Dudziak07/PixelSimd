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
