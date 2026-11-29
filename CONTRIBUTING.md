# Contributing to PixelSimd

Thank you for your interest in contributing to **PixelSimd**! This project is a zero-dependency, zero-LOH-allocation, SIMD-accelerated image processing library for `.NET 8–11`.

---

## Prerequisites

- [.NET SDK 8.0, 9.0, 10.0, and/or 11.0](https://dotnet.microsoft.com/download) (the solution multi-targets `net8.0;net9.0;net10.0;net11.0`).
- Visual Studio 2022+, JetBrains Rider, or VS Code with C# Dev Kit.

---

## Building & Testing

```bash
# Restore and build in Release mode
dotnet build PixelSimd.sln -c Release

# Run unit tests for a specific target framework (e.g. net10.0)
dotnet test tests/PixelSimd.Tests/PixelSimd.Tests.csproj -c Release -f net10.0
```

### Running Benchmarks

Benchmarks use **BenchmarkDotNet** under `benchmarks/PixelSimd.Benchmarks`:

```bash
dotnet run -c Release -f net10.0 --project benchmarks/PixelSimd.Benchmarks -- --filter *QuickBenchmarks*
```

---

## Architectural & Performance Invariants

Pull requests must preserve the core invariants of the library:

1. **Zero external dependencies**: `src/PixelSimd/PixelSimd.csproj` must remain 100% pure managed .NET with zero NuGet or native dependencies.
2. **Zero LOH allocations**: Never allocate large per-frame buffers (`>= 85,000` bytes) on the GC heap inside filters, resizers, or converters. Use `ArrayPool<T>.Shared` (with `try`/`finally` return guarantees), stackalloc buffers, strip/band tiling, or in-place row ring buffers.
3. **SIMD + portable scalar parity**:
   - Implement `Vector512<T>`, `Vector256<T>`, and `Vector128<T>` paths guarded by `IsHardwareAccelerated` and endianness checks (`BitConverter.IsLittleEndian`).
   - Always provide a clean scalar fallback (covering big-endian systems and tail elements) that matches the SIMD output within documented rounding tolerances.
4. **Alpha & boundary consistency**:
   - Preserve alpha in all point, LUT, noise, convolution, and rank filters.
   - Document any rounding, clamping, or border behavior in XML docs and [`docs/MATHEMATICS.md`](docs/MATHEMATICS.md).

---

## Coding Style & Documentation

- Follow [`.editorconfig`](.editorconfig).
- `Nullable` and `TreatWarningsAsErrors` are enabled globally in [`Directory.Build.props`](Directory.Build.props) — all builds must produce **0 warnings**.
- Every public type, method, property, and enum value must have accurate `///` XML documentation (`GenerateDocumentationFile` is enabled).
- Use [Conventional Commits](https://www.conventionalcommits.org/) for commit messages (e.g. `feat(filters): add bilateral filter`, `fix(resizer): handle 1x1 edge case`, `docs: update benchmark table`).

---

## Pull Request Checklist

- [ ] `dotnet build PixelSimd.sln -c Release` succeeds with 0 warnings.
- [ ] All unit tests in `tests/PixelSimd.Tests` pass across available TFMs (including scalar vs SIMD parity tests and edge cases like `1x1`, `0x0`, odd widths, and alpha preservation).
- [ ] Benchmarks show no unintended allocations (`Allocated = 0 B` or minimal pooled overhead) and no regressions.
- [ ] XML documentation and [`docs/MATHEMATICS.md`](docs/MATHEMATICS.md) / [`README.md`](README.md) are updated if public APIs or algorithms changed.
