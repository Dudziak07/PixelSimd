# PixelSimd Benchmark Suite Report

All 6 BenchmarkDotNet suites (**999 benchmarks total**) were executed sequentially in `Release` mode on `.NET 10`:

- **CPU**: AMD Ryzen AI 9 HX PRO 370 (12 physical cores / 24 logical threads)
- **Memory**: 96 GB DDR5-5600
- **OS**: Windows 11 (10.0.26300)
- **Runtime**: `.NET 10.0.15`, `X64 RyuJIT x86-64-v4` (`AVX-512`), BenchmarkDotNet `v0.15.8`
- **Settings**: `IterationCount=8`, `WarmupCount=3` (and `IterationCount=5`, `WarmupCount=2` for `ExtremeScaleBenchmarks`)

To reproduce any suite:

```bash
dotnet run -c Release -f net10.0 --project benchmarks/PixelSimd.Benchmarks -- --filter *QuickBenchmarks*
```

---

## 1. `QuickBenchmarks` (`64×64` to `4K`)

| Method | `64×64` | `640×480` | `1920×1080` | ~FPS (1080p) | `3840×2160` | ~FPS (4K) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 97.01 ns | 9.84 µs | 39.96 µs | 25,025 | 835.37 µs | 1,197 |
| `ChannelR` | 96.84 ns | 9.94 µs | 39.56 µs | 25,275 | 849.49 µs | 1,177 |
| `SwapRB` | 101.60 ns | 9.95 µs | 41.53 µs | 24,080 | 1.33 ms | 750 |
| `BrightnessContrast` | 199.19 ns | 10.52 µs | 47.99 µs | 20,836 | 1.43 ms | 697 |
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
| `Fisheye` | 16.23 µs | 256.53 µs | 959.62 µs | 1,042 | 4.01 ms | 249 |
| `ResizeTo320` | 107.21 µs | 50.05 µs | 48.86 µs | 20,467 | 43.05 µs | 23,230 |
| `ResizeBilinearTo320` | 116.56 µs | 158.73 µs | 115.78 µs | 8,637 | 101.22 µs | 9,880 |
| `ResizeBicubicTo320` | 159.81 µs | 488.53 µs | 465.44 µs | 2,148 | 333.50 µs | 2,998 |
| `ResizeAreaTo320` | 149.29 µs | 418.70 µs | 1.34 ms | 744 | 3.83 ms | 261 |
| `AsciiSimple` | 845.16 ns | 76.95 µs | 239.32 µs | 4,178 | 786.63 µs | 1,271 |
| `AsciiFull` | 910.98 ns | 75.78 µs | 231.07 µs | 4,328 | 793.36 µs | 1,260 |

---

## 2. `PhotoScientificBenchmarks` (`640×512` to `24 MP`)

| Method | `640×512` | `768×512` | `1920×1200` | `4000×3000` (12 MP) | `6000×4000` (24 MP) |
| --- | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 10.63 µs | 12.09 µs | 42.49 µs | 1.31 ms | 2.81 ms |
| `ChannelR` | 10.97 µs | 12.09 µs | 41.04 µs | 1.32 ms | 2.82 ms |
| `SwapRB` | 11.17 µs | 12.59 µs | 41.12 µs | 1.32 ms | 4.75 ms |
| `BrightnessContrast` | 11.64 µs | 13.03 µs | 47.78 µs | 1.61 ms | 2.89 ms |
| `Grayscale` | 16.05 µs | 17.43 µs | 85.04 µs | 1.31 ms | 2.90 ms |
| `BinaryManual` | 17.67 µs | 19.46 µs | 81.80 µs | 1.34 ms | 6.34 ms |
| `Sepia` | 27.37 µs | 29.45 µs | 154.90 µs | 1.31 ms | 2.84 ms |
| `BinaryOtsu` | 251.49 µs | 218.90 µs | 671.79 µs | 2.95 ms | 5.70 ms |
| `GaussianNoiseMono` | 106.46 µs | 122.65 µs | 611.68 µs | 3.05 ms | 5.91 ms |
| `GaussianNoise` | 201.30 µs | 235.09 µs | 1.25 ms | 6.09 ms | 11.08 ms |
| `BoxBlur3x3` | 40.10 µs | 74.64 µs | 273.53 µs | 3.08 ms | 6.02 ms |
| `Sharpen3x3` | 41.14 µs | 47.14 µs | 268.69 µs | 1.46 ms | 3.03 ms |
| `EdgeDetection3x3` | 42.65 µs | 70.48 µs | 285.35 µs | 1.68 ms | 3.46 ms |
| `SobelEdge3x3` | 132.24 µs | 174.75 µs | 665.31 µs | 3.16 ms | 6.05 ms |
| `GaussianBlur5x5` | 204.54 µs | 216.71 µs | 923.66 µs | 4.67 ms | 8.99 ms |
| `GaussianBlur15x15` | 492.19 µs | 568.66 µs | 2.63 ms | 11.39 ms | 20.80 ms |
| `GaussianBlur47x47` | 1.71 ms | 2.07 ms | 9.07 ms | 33.85 ms | 67.83 ms |
| `UnsharpMask` | 362.73 µs | 447.27 µs | 1.98 ms | 9.23 ms | 17.42 ms |
| `Median3x3` | 106.54 µs | 117.31 µs | 355.98 µs | 1.54 ms | 3.12 ms |
| `Median7x7` | 3.30 ms | 3.82 ms | 18.14 ms | 82.14 ms | 175.38 ms |
| `Fisheye` | 263.00 µs | 266.32 µs | 1.13 ms | 7.10 ms | 12.95 ms |
| `ResizeTo320` | 66.72 µs | 36.75 µs | 62.12 µs | 65.83 µs | 53.19 µs |
| `ResizeBilinearTo320` | 141.68 µs | 121.60 µs | 125.37 µs | 141.45 µs | 136.21 µs |
| `ResizeBicubicTo320` | 487.59 µs | 396.90 µs | 418.86 µs | 494.72 µs | 573.26 µs |
| `ResizeAreaTo320` | 493.90 µs | 521.98 µs | 1.47 ms | 5.67 ms | 13.00 ms |
| `AsciiSimple` | 76.72 µs | 80.27 µs | 240.09 µs | 1.13 ms | 2.26 ms |
| `AsciiFull` | 90.62 µs | 81.09 µs | 247.74 µs | 1.19 ms | 2.27 ms |

---

## 3. `StandardFormatsBenchmarks` (`720p` to `4K`)

| Method | `1280×720` | `1920×1080` | `1920×1200` | `2048×1080` | `2560×1440` | `2560×1600` | `2880×1620` | `3840×2160` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 24.54 µs | 37.36 µs | 41.20 µs | 40.78 µs | 160.55 µs | 215.76 µs | 289.85 µs | 837.29 µs |
| `ChannelR` | 24.08 µs | 37.33 µs | 40.51 µs | 40.25 µs | 163.55 µs | 216.55 µs | 292.37 µs | 873.42 µs |
| `SwapRB` | 23.56 µs | 38.35 µs | 43.08 µs | 41.25 µs | 143.63 µs | 219.79 µs | 294.78 µs | 1.02 ms |
| `BrightnessContrast` | 26.34 µs | 43.67 µs | 48.03 µs | 46.83 µs | 163.95 µs | 219.24 µs | 298.34 µs | 1.85 ms |
| `Grayscale` | 31.03 µs | 64.81 µs | 68.18 µs | 72.92 µs | 148.14 µs | 214.07 µs | 287.56 µs | 828.13 µs |
| `BinaryManual` | 33.49 µs | 71.36 µs | 86.83 µs | 82.93 µs | 177.17 µs | 217.40 µs | 291.66 µs | 1.82 ms |
| `Sepia` | 61.70 µs | 125.05 µs | 145.92 µs | 137.85 µs | 240.12 µs | 270.19 µs | 318.10 µs | 833.77 µs |
| `BinaryOtsu` | 352.51 µs | 629.81 µs | 623.94 µs | 659.83 µs | 1.05 ms | 1.21 ms | 1.16 ms | 2.01 ms |
| `GaussianNoiseMono` | 255.76 µs | 541.36 µs | 617.68 µs | 566.96 µs | 935.72 µs | 1.04 ms | 1.18 ms | 2.07 ms |
| `GaussianNoise` | 561.95 µs | 1.08 ms | 1.20 ms | 1.15 ms | 1.91 ms | 2.13 ms | 2.43 ms | 4.27 ms |
| `BoxBlur3x3` | 152.72 µs | 234.49 µs | 258.76 µs | 251.86 µs | 433.85 µs | 493.62 µs | 565.34 µs | 1.60 ms |
| `Sharpen3x3` | 151.69 µs | 244.13 µs | 263.40 µs | 252.58 µs | 415.90 µs | 461.55 µs | 537.14 µs | 987.27 µs |
| `EdgeDetection3x3` | 137.75 µs | 255.73 µs | 276.98 µs | 272.73 µs | 455.46 µs | 518.93 µs | 591.08 µs | 1.15 ms |
| `SobelEdge3x3` | 300.83 µs | 576.68 µs | 665.18 µs | 629.38 µs | 1.01 ms | 1.15 ms | 1.26 ms | 2.20 ms |
| `GaussianBlur5x5` | 414.68 µs | 822.76 µs | 893.19 µs | 877.74 µs | 1.43 ms | 1.59 ms | 1.81 ms | 3.38 ms |
| `GaussianBlur15x15` | 1.11 ms | 2.37 ms | 2.55 ms | 2.50 ms | 3.95 ms | 4.35 ms | 4.88 ms | 8.28 ms |
| `GaussianBlur47x47` | 4.28 ms | 8.16 ms | 8.65 ms | 8.71 ms | 12.78 ms | 13.41 ms | 15.41 ms | 25.75 ms |
| `UnsharpMask` | 859.90 µs | 1.81 ms | 2.06 ms | 1.95 ms | 3.16 ms | 3.56 ms | 3.95 ms | 6.81 ms |
| `Median3x3` | 171.77 µs | 305.92 µs | 352.33 µs | 317.74 µs | 507.00 µs | 562.68 µs | 607.52 µs | 1.05 ms |
| `Median7x7` | 8.08 ms | 15.69 ms | 17.60 ms | 16.80 ms | 26.52 ms | 29.48 ms | 33.21 ms | 57.29 ms |
| `Fisheye` | 442.45 µs | 926.02 µs | 1.26 ms | 957.29 µs | 1.69 ms | 2.03 ms | 2.20 ms | 4.03 ms |
| `ResizeTo320` | 45.03 µs | 50.33 µs | 64.93 µs | 32.73 µs | 39.94 µs | 54.02 µs | 42.27 µs | 43.27 µs |
| `ResizeBilinearTo320` | 115.34 µs | 123.12 µs | 135.00 µs | 113.65 µs | 110.12 µs | 115.35 µs | 125.17 µs | 103.03 µs |
| `ResizeBicubicTo320` | 338.24 µs | 364.82 µs | 443.35 µs | 340.25 µs | 334.26 µs | 370.19 µs | 447.53 µs | 337.81 µs |
| `ResizeAreaTo320` | 586.66 µs | 1.34 ms | 1.69 ms | 2.03 ms | 1.85 ms | 2.01 ms | 3.19 ms | 3.82 ms |
| `AsciiSimple` | 93.61 µs | 236.82 µs | 237.86 µs | 249.09 µs | 349.47 µs | 362.65 µs | 468.67 µs | 772.97 µs |
| `AsciiFull` | 93.26 µs | 240.08 µs | 239.90 µs | 248.28 µs | 334.33 µs | 340.40 µs | 463.83 µs | 782.31 µs |

---

## 4. `PortraitBenchmarks` (`720×1280` to `3000×4000`)

| Method | `720×1280` | `1080×1920` | `1080×2400` | `1290×2796` | `2160×3840` | `3000×4000` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 24.37 µs | 38.69 µs | 46.90 µs | 146.21 µs | 829.56 µs | 1.31 ms |
| `ChannelR` | 23.70 µs | 37.97 µs | 45.89 µs | 121.39 µs | 832.66 µs | 3.03 ms |
| `SwapRB` | 24.14 µs | 39.52 µs | 53.61 µs | 156.65 µs | 1.38 ms | 3.03 ms |
| `BrightnessContrast` | 26.70 µs | 43.54 µs | 54.04 µs | 151.21 µs | 1.40 ms | 2.19 ms |
| `Grayscale` | 31.49 µs | 65.85 µs | 80.95 µs | 162.91 µs | 760.17 µs | 1.28 ms |
| `BinaryManual` | 33.97 µs | 75.93 µs | 103.77 µs | 172.52 µs | 1.39 ms | 2.64 ms |
| `Sepia` | 59.97 µs | 145.31 µs | 169.98 µs | 243.77 µs | 856.81 µs | 1.30 ms |
| `BinaryOtsu` | 378.57 µs | 609.38 µs | 776.59 µs | 785.00 µs | 2.05 ms | 3.37 ms |
| `GaussianNoiseMono` | 315.48 µs | 649.14 µs | 821.30 µs | 994.51 µs | 2.23 ms | 3.24 ms |
| `GaussianNoise` | 509.78 µs | 1.08 ms | 1.33 ms | 1.91 ms | 4.28 ms | 6.10 ms |
| `BoxBlur3x3` | 130.70 µs | 232.50 µs | 276.94 µs | 391.87 µs | 1.01 ms | 2.62 ms |
| `Sharpen3x3` | 145.43 µs | 224.88 µs | 276.77 µs | 389.74 µs | 987.10 µs | 1.46 ms |
| `EdgeDetection3x3` | 143.85 µs | 239.01 µs | 309.69 µs | 423.15 µs | 1.13 ms | 1.65 ms |
| `SobelEdge3x3` | 283.07 µs | 556.58 µs | 686.57 µs | 937.64 µs | 2.14 ms | 3.14 ms |
| `GaussianBlur5x5` | 415.36 µs | 801.20 µs | 976.95 µs | 1.38 ms | 3.15 ms | 4.43 ms |
| `GaussianBlur15x15` | 1.01 ms | 2.18 ms | 2.67 ms | 3.65 ms | 7.94 ms | 11.19 ms |
| `GaussianBlur47x47` | 3.47 ms | 7.00 ms | 8.28 ms | 10.95 ms | 23.21 ms | 32.88 ms |
| `UnsharpMask` | 820.21 µs | 1.66 ms | 2.05 ms | 2.87 ms | 6.57 ms | 9.25 ms |
| `Median3x3` | 219.39 µs | 350.73 µs | 441.98 µs | 398.49 µs | 1.17 ms | 1.58 ms |
| `Median7x7` | 7.80 ms | 16.24 ms | 19.71 ms | 27.86 ms | 58.55 ms | 83.84 ms |
| `Fisheye` | 432.61 µs | 934.14 µs | 1.04 ms | 1.49 ms | 4.04 ms | 7.31 ms |
| `ResizeTo320` | 64.40 µs | 76.40 µs | 91.45 µs | 62.23 µs | 50.80 µs | 95.95 µs |
| `ResizeBilinearTo320` | 126.16 µs | 104.89 µs | 153.32 µs | 126.74 µs | 107.13 µs | 120.78 µs |
| `ResizeBicubicTo320` | 251.98 µs | 255.34 µs | 318.78 µs | 334.10 µs | 250.17 µs | 232.52 µs |
| `ResizeAreaTo320` | 314.37 µs | 428.42 µs | 516.62 µs | 638.72 µs | 1.01 ms | 1.36 ms |
| `AsciiSimple` | 82.20 µs | 204.21 µs | 235.97 µs | 317.31 µs | 825.77 µs | 1.16 ms |
| `AsciiFull` | 76.60 µs | 212.79 µs | 232.23 µs | 330.92 µs | 841.19 µs | 1.16 ms |

---

## 5. `PowerOfTwoBenchmarks` (`16×16` to `4096×4096`)

| Method | `16²` | `32²` | `64²` | `128²` | `256²` | `512²` | `1024²` | `2048²` | `4096²` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 13.97 ns | 55.06 ns | 97.79 ns | 876.37 ns | 3.76 µs | 8.84 µs | 24.12 µs | 229.85 µs | 1.96 ms |
| `ChannelR` | 15.84 ns | 56.14 ns | 98.32 ns | 859.94 ns | 3.75 µs | 8.77 µs | 22.02 µs | 228.23 µs | 1.93 ms |
| `SwapRB` | 18.11 ns | 55.62 ns | 103.54 ns | 808.46 ns | 3.77 µs | 8.79 µs | 23.65 µs | 229.72 µs | 1.92 ms |
| `BrightnessContrast` | 39.87 ns | 96.23 ns | 213.34 ns | 1.21 µs | 4.81 µs | 9.03 µs | 26.70 µs | 231.19 µs | 1.92 ms |
| `Grayscale` | 41.23 ns | 155.75 ns | 352.38 ns | 2.47 µs | 7.10 µs | 12.59 µs | 30.16 µs | 225.35 µs | 1.93 ms |
| `BinaryManual` | 67.03 ns | 187.78 ns | 435.36 ns | 2.69 µs | 8.50 µs | 14.31 µs | 34.70 µs | 231.11 µs | 2.41 ms |
| `Sepia` | 79.06 ns | 347.47 ns | 831.86 ns | 5.39 µs | 15.04 µs | 24.58 µs | 63.24 µs | 261.37 µs | 1.97 ms |
| `BinaryOtsu` | 7.42 µs | 5.66 µs | 11.64 µs | 37.59 µs | 109.17 µs | 228.28 µs | 381.45 µs | 931.49 µs | 3.87 ms |
| `GaussianNoiseMono` | 1.43 µs | 3.96 µs | 9.85 µs | 33.82 µs | 22.09 µs | 76.36 µs | 285.96 µs | 1.06 ms | 4.11 ms |
| `GaussianNoise` | 2.11 µs | 6.57 µs | 11.57 µs | 63.10 µs | 38.64 µs | 161.88 µs | 551.24 µs | 2.18 ms | 8.15 ms |
| `BoxBlur3x3` | 424.10 ns | 1.16 µs | 1.64 µs | 7.80 µs | 25.94 µs | 28.05 µs | 160.74 µs | 483.17 µs | 2.62 ms |
| `Sharpen3x3` | 338.13 ns | 1.07 µs | 2.26 µs | 7.08 µs | 26.72 µs | 30.60 µs | 162.16 µs | 497.26 µs | 2.09 ms |
| `EdgeDetection3x3` | 479.21 ns | 1.81 µs | 3.42 µs | 9.11 µs | 30.54 µs | 32.79 µs | 166.78 µs | 536.06 µs | 2.41 ms |
| `SobelEdge3x3` | 865.99 ns | 4.00 µs | 9.58 µs | 33.84 µs | 116.16 µs | 97.56 µs | 325.80 µs | 1.11 ms | 4.31 ms |
| `GaussianBlur5x5` | 736.57 ns | 2.46 µs | 5.10 µs | 33.46 µs | 117.56 µs | 159.57 µs | 431.19 µs | 1.61 ms | 6.43 ms |
| `GaussianBlur15x15` | 323.70 ns | 2.79 µs | 10.79 µs | 79.80 µs | 342.46 µs | 371.26 µs | 1.16 ms | 4.38 ms | 14.85 ms |
| `GaussianBlur47x47` | 11.05 ns | 10.00 ns | 8.20 µs | 162.87 µs | 850.12 µs | 1.29 ms | 4.17 ms | 13.14 ms | 46.29 ms |
| `UnsharpMask` | 575.20 ns | 3.84 µs | 14.01 µs | 63.36 µs | 275.16 µs | 288.45 µs | 908.37 µs | 3.54 ms | 12.59 ms |
| `Median3x3` | 4.10 µs | 9.62 µs | 13.01 µs | 27.37 µs | 72.39 µs | 102.74 µs | 208.40 µs | 603.92 µs | 2.21 ms |
| `Median7x7` | 9.37 µs | 42.74 µs | 268.83 µs | 1.37 ms | 5.31 ms | 2.62 ms | 8.65 ms | 29.84 ms | 115.44 ms |
| `Fisheye` | 4.82 µs | 12.74 µs | 16.46 µs | 19.42 µs | 56.82 µs | 246.57 µs | 719.45 µs | 2.97 ms | 12.32 ms |
| `ResizeTo320` | 87.81 µs | 88.95 µs | 140.47 µs | 85.90 µs | 87.97 µs | 53.38 µs | 55.45 µs | 103.61 µs | 86.53 µs |
| `ResizeBilinearTo320` | 92.04 µs | 98.67 µs | 166.04 µs | 139.59 µs | 195.92 µs | 186.67 µs | 194.06 µs | 211.85 µs | 238.89 µs |
| `ResizeBicubicTo320` | 118.73 µs | 133.75 µs | 237.39 µs | 212.07 µs | 322.89 µs | 494.79 µs | 600.66 µs | 623.56 µs | 648.36 µs |
| `ResizeAreaTo320` | 117.30 µs | 131.20 µs | 203.81 µs | 185.04 µs | 250.62 µs | 474.44 µs | 858.38 µs | 2.95 ms | 8.06 ms |
| `AsciiSimple` | 130.09 ns | 177.43 ns | 1.22 µs | 2.96 µs | 12.53 µs | 53.58 µs | 104.31 µs | 356.02 µs | 1.52 ms |
| `AsciiFull` | 107.77 ns | 171.62 ns | 1.23 µs | 3.22 µs | 12.55 µs | 52.23 µs | 100.68 µs | 381.73 µs | 1.55 ms |

*(Note: `GaussianBlur47x47` is a no-op on `16×16` and `32×32` because image dimensions are smaller than the `47×47` kernel.)*

---

## 6. `ExtremeScaleBenchmarks` (`8K` to `16K×16K`)

| Method | `7680×4320` (8K) | `8192×8192` | `8192×5464` (45 MP) | `15360×8640` (16K) | `16384×16384` (268 MP) |
| --- | ---: | ---: | ---: | ---: | ---: |
| `Negative` | 4.02 ms | 8.12 ms | 5.44 ms | 16.32 ms | 32.84 ms |
| `ChannelR` | 4.05 ms | 8.14 ms | 5.43 ms | 16.32 ms | 39.09 ms |
| `SwapRB` | 4.06 ms | 8.13 ms | 5.43 ms | 16.29 ms | 74.40 ms |
| `BrightnessContrast` | 4.13 ms | 8.10 ms | 5.38 ms | 16.29 ms | 74.13 ms |
| `Grayscale` | 4.07 ms | 8.09 ms | 5.39 ms | 16.37 ms | 32.83 ms |
| `BinaryManual` | 4.00 ms | 8.13 ms | 5.48 ms | 16.35 ms | 74.45 ms |
| `Sepia` | 4.30 ms | 8.21 ms | 5.46 ms | 16.76 ms | 34.70 ms |
| `BinaryOtsu` | 9.75 ms | 15.35 ms | 10.06 ms | 33.38 ms | 67.67 ms |
| `GaussianNoiseMono` | 6.36 ms | 14.83 ms | 8.09 ms | 23.89 ms | 48.05 ms |
| `GaussianNoise` | 12.85 ms | 29.78 ms | 15.89 ms | 46.12 ms | 91.82 ms |
| `BoxBlur3x3` | 4.97 ms | 8.90 ms | 12.82 ms | 39.73 ms | 79.70 ms |
| `Sharpen3x3` | 4.81 ms | 8.57 ms | 6.46 ms | 19.16 ms | 37.86 ms |
| `EdgeDetection3x3` | 5.03 ms | 9.77 ms | 6.57 ms | 20.01 ms | 38.83 ms |
| `SobelEdge3x3` | 7.72 ms | 15.38 ms | 8.71 ms | 28.23 ms | 64.44 ms |
| `GaussianBlur5x5` | 12.72 ms | 23.06 ms | 17.91 ms | 49.93 ms | 101.61 ms |
| `GaussianBlur15x15` | 26.74 ms | 56.73 ms | 34.68 ms | 94.33 ms | 192.86 ms |
| `GaussianBlur47x47` | 74.31 ms | 168.49 ms | 97.57 ms | 267.74 ms | 544.98 ms |
| `UnsharpMask` | 24.41 ms | 46.39 ms | 27.20 ms | 75.11 ms | 152.99 ms |
| `Median3x3` | 4.63 ms | 8.78 ms | 6.70 ms | 19.50 ms | 51.98 ms |
| `Median7x7` | 250.78 ms | 546.44 ms | 326.46 ms | 973.91 ms | 2.24 s |
| `Fisheye` | 17.48 ms | 50.55 ms | 20.54 ms | 55.35 ms | 236.01 ms |
| `ResizeTo320` | 46.40 µs | 145.72 µs | 38.19 µs | 23.60 µs | 244.65 µs |
| `ResizeBilinearTo320` | 125.98 µs | 356.20 µs | 95.02 µs | 78.80 µs | 909.93 µs |
| `ResizeBicubicTo320` | 499.85 µs | 1.06 ms | 334.42 µs | 241.77 µs | 2.79 ms |
| `ResizeAreaTo320` | 13.96 ms | 29.76 ms | 14.18 ms | 38.76 ms | 106.76 ms |
| `AsciiSimple` | 3.23 ms | 6.79 ms | 4.06 ms | 11.86 ms | 36.76 ms |
| `AsciiFull` | 3.07 ms | 6.78 ms | 4.03 ms | 11.81 ms | 36.75 ms |
