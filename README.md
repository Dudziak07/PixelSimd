# PixelSimd

Zero-allocation, SIMD-accelerated (`AVX-512` / `AVX2` / `Vector128`) pure .NET image processing library supporting `.NET 8`, `.NET 9`, `.NET 10`, and `.NET 11`.

## Features

- **Zero external native dependencies** — 100% pure managed C# with hardware-accelerated SIMD intrinsics.
- **Zero LOH allocations** — `ArrayPool<T>` ring buffers, boundary seam snapshots, and in-place parallel band processing.
- **Multi-targeted for .NET 8–11** — ships optimized `lib/net8.0`, `lib/net9.0`, `lib/net10.0`, and `lib/net11.0` assemblies with runtime-specific optimizations.

## Quickstart

```csharp
using PixelSimd;

var buffer = ImageBuffer.CreateUninitialized(1920, 1080);
```
