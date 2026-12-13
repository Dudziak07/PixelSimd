# Mathematical & Algorithmic Reference

This document specifies the exact mathematical formulations, numerical precision, rounding, boundary handling, and alpha-channel behavior implemented in **PixelSimd**.

---

## 1. Pixel Representation & General Policies

### 1.1 `PixelData` Layout
Every pixel is stored as an unpremultiplied 32-bit RGBA `readonly record struct`:

$$
\text{PixelData} = (R, G, B, A) \in \{0, 1, \dots, 255\}^4, \qquad \text{sizeof}(\text{PixelData}) = 4\text{ bytes}
$$

In memory (`[StructLayout(LayoutKind.Sequential, Size = 4)]`), channels are laid out in byte order `[R, G, B, A]`. On little-endian architectures, a pixel is packed into a 32-bit `uint` as `(A << 24) | (B << 16) | (G << 8) | R`.

### 1.2 Alpha Channel Policy
- **Color, point, LUT, noise, convolution, rank, and bilateral filters** preserve the source alpha channel $A$ unchanged.
- **`FlipFilter` and lossless `ImageTransformer` operations (`Flip`, `Rotate90`, `Rotate180`, `Rotate270`, `Transpose`, `AntiTranspose`)** permute pixels losslessly, preserving $(R, G, B, A)$ identically.
- **`ImageResizer` and resampled `ImageTransformer` operations (`Rotate`, `Shear`, `TransformAffine`)** interpolate all four channels $(R, G, B, A)$ identically (`ImageTransformer` fills out-of-bounds pixels with `background`, defaulting to `(0, 0, 0, 0)`).
- **`FisheyeFilter`** copies $(R, G, B, A)$ from the nearest source pixel inside the unit disk and fills pixels outside the unit disk with opaque black $(0, 0, 0, 255)$.
- **`AsciiConverter`** ignores the alpha channel and computes luminance from $(R, G, B)$ only.

### 1.3 Boundary Handling Policy
- **Convolution filters, `MedianFilter`, & `BilateralFilter` (`BorderMode`)**: Out-of-bounds coordinates along each axis of length $N \ge 1$ are resolved according to `BorderMode`:
  - **`BorderMode.Clamp`** (default for `BoxBlurFilter`, `GaussianBlurFilter`, `SharpenFilter`, `UnsharpMaskFilter`, `MedianFilter`, `BilateralFilter`, and `ConvolutionFilterBase`):
    $$
    \phi_{\text{clamp}}(c, N) = \operatorname{clamp}(c,\, 0,\, N - 1)
    $$
    extending the edge pixel outward (`a | a b c d | d`).
  - **`BorderMode.Reflect`** (default for `EdgeDetectionFilter` and `SobelEdgeFilter`):
    $$
    \phi_{\text{reflect}}(c, N) = \begin{cases}
    0, & N = 1 \\
    p - m, & m = (c \bmod p + p) \bmod p \ge N, \quad p = 2(N - 1) \\
    m, & \text{otherwise}
    \end{cases}
    $$
    reflecting coordinates around the edge pixel without duplicating it (`c b | a b c d | c b`, OpenCV `BORDER_REFLECT_101`).
  - **`BorderMode.Preserve`**: Only the interior region $[r, W - r - 1] \times [r, H - r - 1]$ ($r = \lfloor K / 2 \rfloor$) is filtered; the outer $r$-pixel border retains its original pixel values, and if $W < K$ or $H < K$, the filter is a no-op.
- **`ImageResizer`**: Source sampling coordinates are clamped to $[0, W_{\text{src}} - 1] \times [0, H_{\text{src}} - 1]$ (edge clamping).
- **`ImageTransformer` (`Rotate`, `Shear`, `TransformAffine`)**: Inverse-mapped source coordinates outside $[-0.5, W_{\text{src}} - 0.5] \times [-0.5, H_{\text{src}} - 0.5]$ are filled with `background`. Inside that domain, interpolation neighbor indices are clamped to $[0, W_{\text{src}} - 1] \times [0, H_{\text{src}} - 1]$.

---

## 2. Color Space & Point / LUT Operations

### 2.1 ITU-R BT.601 Luminance (`GrayscaleFilter`, `PixelOperations.ApplyGrayscale`)
Scalar reference (`ColorCalculator.ToGrayscale`):

$$
Y = \left\lfloor 0.299\,R + 0.587\,G + 0.114\,B \right\rfloor
$$

Little-endian SIMD paths (`Vector512` / `Vector256` / `Vector128`) use exact Q15 fixed-point arithmetic (weights sum to $2^{15} = 32768$):

$$
Y_{\text{SIMD}} = \left\lfloor \frac{9798\,R + 19235\,G + 3735\,B}{32768} \right\rfloor
$$

Each output pixel becomes $(Y, Y, Y, A)$.

### 2.2 Negative (`NegativeFilter`)
$$
(R', G', B', A') = (255 - R,\, 255 - G,\, 255 - B,\, A)
$$

### 2.3 Channel Isolation & Swapping (`ChannelFilter`, `SwapChannelsFilter`)
- **Channel isolation** (`ChannelSelector.R` / `G` / `B`): Bitwise mask zeroes the two unselected RGB channels while preserving the selected channel and $A$.
- **Channel swap** (`SwapMode.RB` / `RG` / `GB`): Byte-level permutation of the two selected RGB channels while preserving $A$.

### 2.4 Sepia Tone (`SepiaFilter`)
Applies the standard W3C / Microsoft color matrix in Q15 fixed-point arithmetic, clamped to $[0, 255]$:

$$
\begin{bmatrix} R' \\ G' \\ B' \end{bmatrix}
=
\min\!\left(255,\;
\left\lfloor
\frac{1}{32768}
\begin{bmatrix}
12878 & 25199 & 6193 \\
11436 & 22479 & 5505 \\
8913 & 17498 & 4293
\end{bmatrix}
\begin{bmatrix} R \\ G \\ B \end{bmatrix}
\right\rfloor
\right)
$$

Approximate floating-point equivalents:
- $R' \approx 0.3930\,R + 0.7690\,G + 0.1890\,B$
- $G' \approx 0.3490\,R + 0.6860\,G + 0.1680\,B$
- $B' \approx 0.2720\,R + 0.5340\,G + 0.1310\,B$

### 2.5 Brightness & Contrast (`BrightnessContrastFilter`)
For brightness $B \in [-255, 255]$ and contrast $C \in [0.0, 3.0]$ (`NaN` maps to `1.0`), a 256-entry lookup table (LUT) is precomputed and applied to $R$, $G$, and $B$ via `PixelOperations.ApplyLut`:

$$
\text{LUT}[i] = \operatorname{clamp}\!\left(\operatorname{round}\big((i - 128) \cdot C + 128 + B\big),\; 0,\; 255\right), \quad i \in \{0, \dots, 255\}
$$

If $B = 0$ and $|C - 1.0| < 10^{-6}$, the filter is a no-op.

### 2.6 Gamma Correction (`GammaFilter`)
For gamma exponent $\gamma \in [0.01, 10.0]$ (`NaN` maps to `1.0`), a 256-entry lookup table (LUT) is precomputed and applied to $R$, $G$, and $B$ via `PixelOperations.ApplyLut` while preserving $A$:

$$
\text{LUT}[i] = \operatorname{clamp}\!\left(\operatorname{round}\!\left(255 \cdot \left(\frac{i}{255}\right)^{1 / \gamma}\right),\; 0,\; 255\right), \quad i \in \{0, \dots, 255\}
$$

Values $\gamma > 1.0$ brighten midtones, $\gamma < 1.0$ darken midtones, and endpoints $0$ and $255$ remain fixed. If $|\gamma - 1.0| < 10^{-6}$, the filter is a no-op.

---

## 3. Thresholding & Binarization (`BinaryFilter`)

Let $h[0..255]$ be the 256-bin histogram of Q15 Rec. 601 luminance $Y \in \{0, \dots, 255\}$ over all $N = W \cdot H$ pixels. Given threshold $T \in [0, 255]$, every pixel is mapped to:

$$
(R', G', B', A') = \begin{cases} (0, 0, 0, A), & Y < T \\ (255, 255, 255, A), & Y \ge T \end{cases}
$$

### 3.1 `BinarizationMethod.Manual`
Uses `ManualThreshold` directly ($T \in [0, 255]$).

### 3.2 `BinarizationMethod.PercentBlack` (p-tile; Doyle, 1962)
Given target black fraction $p \in [0.0, 1.0]$, selects the smallest intensity $T \in \{0, \dots, 255\}$ such that the cumulative histogram reaches $\lfloor N \cdot p \rfloor$:

$$
T = \min \left\{ t \in \{0, \dots, 255\} \;\middle|\; \sum_{i=0}^{t} h[i] \ge \lfloor N \cdot p \rfloor \right\}
$$

### 3.3 `BinarizationMethod.MeanIterative` (ISODATA; Ridler & Calvard, 1978)
Initializes $T_0 = \lfloor \frac{1}{N} \sum_{i=0}^{255} i \, h[i] \rfloor$ and iterates up to $100$ steps until $T_{k+1} = T_k$:

$$
\mu_{\text{bg}}(T_k) = \frac{\sum_{i=0}^{T_k} i \, h[i]}{\sum_{i=0}^{T_k} h[i]}, \qquad
\mu_{\text{fg}}(T_k) = \frac{\sum_{i=T_k+1}^{255} i \, h[i]}{\sum_{i=T_k+1}^{255} h[i]}
$$

$$
T_{k+1} = \operatorname{round}\!\left(\frac{\mu_{\text{bg}}(T_k) + \mu_{\text{fg}}(T_k)}{2}\right)
$$

(Empty background/foreground classes fall back to $0$ and $255$ respectively.)

### 3.4 `BinarizationMethod.Otsu` (Otsu, 1979)
Finds the threshold $T \in \{0, \dots, 255\}$ maximizing the inter-class variance $\sigma_B^2(t)$:

$$
\sigma_B^2(t) = \omega_0(t)\,\omega_1(t)\,\big(\mu_0(t) - \mu_1(t)\big)^2
$$

where $\omega_0(t) = \sum_{i=0}^{t} \frac{h[i]}{N}$, $\omega_1(t) = 1 - \omega_0(t)$, and $\mu_0(t), \mu_1(t)$ are the corresponding class means. Strict `>` comparison breaks ties in favor of the lowest threshold.

---

## 4. Additive White Gaussian Noise (`GaussianNoiseFilter`)

Given normalized standard deviation $\sigma \in [0.0, 1.0]$ (`NaN` maps to `0.0`), the pixel-domain standard deviation is $\sigma_{\text{px}} = 255\,\sigma$.

1. **Thread-count-independent deterministic seeding**: Each row $y$ (and scalar tail start) derives its PRNG state from `(Seed, y)` via **SplitMix64**, ensuring identical output regardless of thread count or CPU SIMD width.
2. **PRNG**: Vectorized **xoshiro128+** (16 lanes on AVX-512, 8 lanes on AVX2) and scalar **xoroshiro128++** (Blackman & Vigna, 2018).
3. **Box–Muller Transform** (Box & Muller, 1958): Pairs of uniform deviates $u_1 \in (0, 1]$, $u_2 \in [0, 1)$ produce independent standard normal samples:

$$
z_0 = \sqrt{-2 \ln u_1}\,\cos(2\pi u_2), \qquad z_1 = \sqrt{-2 \ln u_1}\,\sin(2\pi u_2)
$$

SIMD paths evaluate $\ln(u_1)$ and $(\sin, \cos)(2\pi u_2)$ using degree-8 / degree-7/6 minimax polynomial approximations with range reduction.
4. **Channel update**:
   - **Color mode** (`Monochrome = false`): independent samples $z_R, z_G, z_B \sim \mathcal{N}(0, 1)$ per channel: $c' = \operatorname{clamp}(\operatorname{round}(c + \sigma_{\text{px}} z_c), 0, 255)$.
   - **Monochrome mode** (`Monochrome = true`): single sample $z \sim \mathcal{N}(0, 1)$ shared across $R$, $G$, and $B$.

---

## 5. Geometric Distortion (`FisheyeFilter`)

Let $(c_x, c_y) = \left(\frac{W - 1}{2}, \frac{H - 1}{2}\right)$ and $R_{\max} = \min(c_x, c_y)$. Given `Strength` $s \in \mathbb{R}$:

$$
\gamma = \begin{cases} 1 + s, & s \ge 0 \\ \dfrac{1}{1 - s}, & s < 0 \end{cases}
$$

For each destination pixel $(x, y)$, normalized coordinates are $\Delta x = (x - c_x) / R_{\max}$, $\Delta y = (y - c_y) / R_{\max}$, with radial distance $r = \sqrt{\Delta x^2 + \Delta y^2}$:

- If $r < 1.0$: source coordinates are mapped via $r' = r^{\gamma}$:
  $$
  x_{\text{src}} = c_x + r^{\gamma - 1}\,R_{\max}\,\Delta x, \qquad
  y_{\text{src}} = c_y + r^{\gamma - 1}\,R_{\max}\,\Delta y
  $$
  sampled with nearest-neighbor rounding `(int)(src + 0.5)` clamped to $[0, W-1] \times [0, H-1]$.
- If $r \ge 1.0$: output pixel is set to $(0, 0, 0, 255)$.

---

## 6. Linear Convolution Filters (`PixelSimd.Filters.Convolution`)

### 6.1 General 2D Convolution (`ConvolutionFilterBase`)
For an odd $K \times K$ kernel $M$ ($r = \lfloor K/2 \rfloor$), factor $f$, bias $b$, and coordinate mapping $\phi$ determined by `BorderMode` (`Clamp` by default):

$$
S_c(x, y) = \sum_{k_y = -r}^{r} \sum_{k_x = -r}^{r} M[k_y + r,\, k_x + r] \cdot I_c\!\big(\phi(x + k_x, W),\, \phi(y + k_y, H)\big)
$$

$$
I'_c(x, y) = \operatorname{clamp}\!\left(\left\lfloor f \cdot \tilde{S}_c(x, y) + b \right\rfloor,\; 0,\; 255\right)
$$

where $\tilde{S}_c = |S_c|$ if `UseAbsoluteValue` is true, else $S_c$.

### 6.2 Box Blur 3×3 (`BoxBlurFilter`)
$$
M = \begin{bmatrix} 1 & 1 & 1 \\ 1 & 1 & 1 \\ 1 & 1 & 1 \end{bmatrix}, \qquad f = \frac{1}{9}
$$

The SIMD path computes exact integer division by 9 for all $S \in [0, 2295]$ via `ushort` multiply-high:

$$
\left\lfloor \frac{S}{9} \right\rfloor = \left\lfloor \frac{S \cdot 7282}{65536} \right\rfloor
$$

### 6.3 Separable Gaussian Blur (`GaussianBlurFilter`)
For odd `KernelSize` $K \in [3, 63]$ ($r = (K - 1)/2$) and $\sigma \in [0.1, 10.0]$ (`NaN` maps to `1.4`), the 1D symmetric kernel weights are:

$$
w[d] = \frac{\exp\!\left(-\dfrac{d^2}{2\sigma^2}\right)}{\sum_{k=-r}^{r} \exp\!\left(-\dfrac{k^2}{2\sigma^2}\right)}, \qquad d \in \{-r, \dots, r\}
$$

`GaussianBlurFilter.FromSigma(sigma)` selects $K = \operatorname{clamp}(2 \lceil 3\sigma \rceil + 1,\, 3,\, 63)$ (odd). Convolution is executed separably (horizontal pass to `float32`, vertical pass back to `byte` via clamping truncation).

### 6.4 Laplacian Edge Detection 3×3 (`EdgeDetectionFilter`)
8-connected discrete Laplacian with absolute value:

$$
M = \begin{bmatrix} -1 & -1 & -1 \\ -1 & 8 & -1 \\ -1 & -1 & -1 \end{bmatrix}, \qquad
I'_c = \min\!\left(255,\; \left| 9\,I_c(x, y) - \sum_{k_y=-1}^{1}\sum_{k_x=-1}^{1} I_c(x+k_x, y+k_y) \right|\right)
$$

### 6.5 Sharpen 3×3 (`SharpenFilter`)
4-connected Laplacian sharpening:

$$
M = \begin{bmatrix} 0 & -1 & 0 \\ -1 & 5 & -1 \\ 0 & -1 & 0 \end{bmatrix}, \qquad
I'_c = \operatorname{clamp}\!\big(5\,I_c(x, y) - I_c(x, y-1) - I_c(x, y+1) - I_c(x-1, y) - I_c(x+1, y),\; 0,\; 255\big)
$$

### 6.6 Sobel Edge Detection (`SobelEdgeFilter`)
Computes Q15 Rec. 601 grayscale luminance $Y(x, y)$ and applies the $3 \times 3$ Sobel operators (Sobel & Feldman, 1968):

$$
G_x = \begin{bmatrix} -1 & 0 & 1 \\ -2 & 0 & 2 \\ -1 & 0 & 1 \end{bmatrix} * Y, \qquad
G_y = \begin{bmatrix} -1 & -2 & -1 \\ 0 & 0 & 0 \\ 1 & 2 & 1 \end{bmatrix} * Y
$$

$$
G = \min\!\left(255,\; \left\lfloor \sqrt{G_x^2 + G_y^2} \right\rfloor\right), \qquad
(R', G', B', A') = (G, G, G, A)
$$

### 6.7 Unsharp Masking (`UnsharpMaskFilter`)
Fused single-pass Gaussian blur + thresholded detail boost with `Sigma` $\sigma \in [0.1, 10.0]$, `Amount` $\alpha \in [0.0, 5.0]$, `Threshold` $\tau \in [0, 255]$, and `KernelSize` $K \in [3, 63]$ (default $K = \operatorname{clamp}(2 \lceil 3\sigma \rceil + 1, 3, 63)$):

$$
B_c(x, y) = (G_\sigma * I_c)(x, y), \qquad \Delta_c = I_c(x, y) - B_c(x, y)
$$

$$
\tilde{\Delta}_c = \begin{cases} 0, & \tau > 0 \text{ and } |\Delta_c| < \tau \\ \Delta_c, & \text{otherwise} \end{cases}
$$

$$
I'_c(x, y) = \operatorname{clamp}\!\left(\left\lfloor I_c(x, y) + \alpha \cdot \tilde{\Delta}_c \right\rfloor,\; 0,\; 255\right)
$$

---

## 7. Non-Linear Spatial Filters

### 7.1 Median Filter (`MedianFilter`)

For odd `KernelSize` $K \in [3, 31]$, each channel $R, G, B$ is filtered independently over the $K \times K$ neighborhood using `BorderMode` (`Clamp` by default; alpha preserved):

$$
I'_c(x, y) = \operatorname{median}\!\big\{\, I_c(\phi(x + k_x, W),\, \phi(y + k_y, H)) \;\big|\; -r \le k_x, k_y \le r \,\big\}
$$

- **$K = 3$**: Exact **19-comparator sorting network** (`Median9`) vectorized across `Vector512<byte>` (64 bytes) and `Vector256<byte>` (32 bytes).
- **$K \in [5, 31]$**: **$O(1)$ Constant-Time Median Filter (CTMF)** (Perreault & Hébert, 2007) maintaining column histograms with 16 coarse (4-bit MSB) + 256 fine bins, selecting the smallest intensity whose cumulative count exceeds $\lfloor K^2 / 2 \rfloor$.

### 7.2 Edge-Preserving Bilateral Filter (`BilateralFilter`)

For odd `KernelSize` $K \in [3, 31]$ ($r = (K - 1) / 2$), finite positive spatial standard deviation $\sigma_s > 0$, and finite positive range standard deviation $\sigma_r > 0$ (Tomasi & Manduchi, 1998):

$$
I'_c(x, y) = \operatorname{clamp}\!\left(\left\lfloor \frac{\sum_{dy=-r}^{r}\sum_{dx=-r}^{r} w_s(dx, dy)\,w_r(I(x+dx, y+dy), I(x, y))\,I_c(x+dx, y+dy)}{\sum_{dy=-r}^{r}\sum_{dx=-r}^{r} w_s(dx, dy)\,w_r(I(x+dx, y+dy), I(x, y))} + 0.5 \right\rfloor,\; 0,\; 255\right)
$$

for $c \in \{R, G, B\}$, with alpha $A$ preserved untouched and out-of-bounds coordinates handled via `BorderMode` (`Clamp` by default):

- **Spatial weight**: Precomputed $K \times K$ table $w_s(dx, dy) = \exp\!\left(-\frac{dx^2 + dy^2}{2\sigma_s^2}\right)$.
- **Joint RGB range weight**: Uses mean per-channel L1 intensity distance $\Delta = \frac{|R_q - R_p| + |G_q - G_p| + |B_q - B_p|}{3} \in [0, 255]$ via a precomputed 766-entry lookup table over $s = |R_q - R_p| + |G_q - G_p| + |B_q - B_p| \in [0, 765]$ in the scalar fallback, and in-register base-2 exponential reduction ($w_s \cdot w_r = 2^{t}$ with a degree-5 Horner polynomial on $f \in [-0.5, 0.5]$, zero LUT gathers, zero `unsafe` code) in `Avx512F` and `Avx2` SIMD paths:
  $$
  w_r(s) = \exp\!\left(-\frac{(s / 3)^2}{2\sigma_r^2}\right) = \exp\!\left(-\frac{s^2}{18\sigma_r^2}\right)
  $$
  This avoids chromatic fringing on color edges while matching $[0, 255]$ per-channel intensity units identically on grayscale images.
- **`BilateralFilter.FromSigmas`**: Selects $K = \operatorname{clamp}\!\left(2\lceil 2\sigma_s \rceil + 1,\; 3,\; 31\right)$ (odd).

---

## 8. Image Resampling (`ImageResizer`)

Let $W_{\text{src}}, H_{\text{src}}$ and $W_{\text{dst}}, H_{\text{dst}}$ be source and destination dimensions. All four channels $(R, G, B, A)$ are resampled identically with coordinates clamped to $[0, N_{\text{src}} - 1]$.

When using the single-dimension overload `Resize(source, newWidth[, mode])`, height defaults to:

$$
H_{\text{dst}} = \max\!\left(1,\; \left\lfloor W_{\text{dst}} \cdot \frac{H_{\text{src}}}{W_{\text{src}}} \cdot 0.5 \right\rfloor\right)
$$

### 8.1 `ResizeMode.NearestNeighbor`
$$
x_{\text{src}} = \min\!\left(\operatorname{round}\!\left(x \cdot \frac{W_{\text{src}}}{W_{\text{dst}}}\right),\; W_{\text{src}} - 1\right)
$$

### 8.2 `ResizeMode.Bilinear`
Center-aligned coordinate mapping per axis ($N = N_{\text{src}}$, $M = N_{\text{dst}}$):

$$
c(d) = (d + 0.5)\frac{N}{M} - 0.5, \qquad i_0 = \lfloor c(d) \rfloor, \qquad f = c(d) - i_0
$$

Interpolates clamped taps $i_0$ (weight $1 - f$) and $i_0 + 1$ (weight $f$) separably in `float32`, rounded via $\lfloor \operatorname{clamp}(v, 0, 255) + 0.5 \rfloor$.

### 8.3 `ResizeMode.Bicubic` (Catmull–Rom Spline, $a = -0.5$)
Uses the same center-aligned $c(d)$, $i_0 = \lfloor c(d) \rfloor$, $t = c(d) - i_0$, and 4 clamped taps $i_0 - 1, i_0, i_0 + 1, i_0 + 2$ with the Catmull–Rom cubic kernel (Catmull & Rom, 1974; Keys, 1981):

$$
W(x) = \begin{cases}
1.5\,|x|^3 - 2.5\,|x|^2 + 1, & |x| < 1 \\
-0.5\,|x|^3 + 2.5\,|x|^2 - 4\,|x| + 2, & 1 \le |x| < 2 \\
0, & |x| \ge 2
\end{cases}
$$

Weights $[W(t + 1),\, W(t),\, W(1 - t),\, W(2 - t)]$ are normalized to sum to $1.0$ and applied separably in `float32`.

### 8.4 `ResizeMode.Area` (Box-Overlap Averaging)
- On axes where $M \ge N$ (upscaling): uses the 2-tap **Bilinear** kernel.
- On axes where $M < N$ (downscaling): maps destination interval $[d \cdot s,\, (d + 1) \cdot s]$ with $s = N / M$ over all source pixels $k \in [\lfloor d \cdot s \rfloor,\, \lceil (d + 1) \cdot s \rceil - 1]$ weighted by exact interval overlap:

$$
w_k = \min\!\big((d + 1)s,\; k + 1\big) - \max\!\big(d s,\; k\big), \qquad \hat{w}_k = \frac{w_k}{\sum_j w_j}
$$

---

## 9. Geometric Transformations (`FlipFilter`, `ImageTransformer`)

### 9.1 Orthogonal Flips, Rotations & Transposes
For an image of dimensions $W \times H$ and pixel coordinates $(x, y) \in \{0, \dots, W - 1\} \times \{0, \dots, H - 1\}$:

| Operation | Output Dimensions | Forward Mapping $(x, y) \mapsto (x', y')$ |
| --- | --- | --- |
| `FlipMode.Horizontal` | $W \times H$ | $(W - 1 - x,\; y)$ |
| `FlipMode.Vertical` | $W \times H$ | $(x,\; H - 1 - y)$ |
| `FlipMode.Both` / `Rotate180` | $W \times H$ | $(W - 1 - x,\; H - 1 - y)$ |
| `Rotate90` | $H \times W$ | $(H - 1 - y,\; x)$ |
| `Rotate270` | $H \times W$ | $(y,\; W - 1 - x)$ |
| `Transpose` | $H \times W$ | $(y,\; x)$ |
| `AntiTranspose` | $H \times W$ | $(H - 1 - y,\; W - 1 - x)$ |

- `FlipFilter` mutates the buffer in place using SIMD `Vector512<uint>` / `Vector256<uint>` / `Vector128<uint>` element reversal (`Horizontal`, `Both`) and register-only SIMD row swaps (`Vertical`).
- `Transpose`, `AntiTranspose`, `Rotate90`, and `Rotate270` execute via cache-blocked $16 \times 16$ tiled `Avx2` $8 \times 8$ and `Sse2` $4 \times 4$ `uint` transposes.

### 9.2 General 2D Affine Transform (`TransformAffine`)
Given an invertible $3 \times 2$ row-vector affine matrix $M$ defining forward mapping $[x', y'] = [x, y, 1] M$, `TransformAffine` computes $M^{-1}$ and maps each destination pixel $(d_x, d_y)$ to source coordinates:

$$
x_{\text{src}} = d_x M^{-1}_{11} + d_y M^{-1}_{21} + M^{-1}_{31}, \qquad
y_{\text{src}} = d_x M^{-1}_{12} + d_y M^{-1}_{22} + M^{-1}_{32}
$$

Each scanline is analytically clipped against $[-0.5, W_{\text{src}} - 0.5] \times [-0.5, H_{\text{src}} - 0.5]$; out-of-bounds margins are filled with `background`, and in-bounds pixels are sampled with neighbor indices clamped to $[0, W_{\text{src}} - 1] \times [0, H_{\text{src}} - 1]$:
- **`ResizeMode.NearestNeighbor`**: $(i_x, i_y) = (\operatorname{clamp}(\lfloor x_{\text{src}} + 0.5 \rfloor, 0, W_{\text{src}} - 1),\; \operatorname{clamp}(\lfloor y_{\text{src}} + 0.5 \rfloor, 0, H_{\text{src}} - 1))$.
- **`ResizeMode.Bilinear`** (and **`ResizeMode.Area`**, aliased to Bilinear for 2D warps): $2 \times 2$ interpolation with fractional weights $f_x = x_{\text{src}} - \lfloor x_{\text{src}} \rfloor$, $f_y = y_{\text{src}} - \lfloor y_{\text{src}} \rfloor$.
- **`ResizeMode.Bicubic`**: $4 \times 4$ Catmull–Rom interpolation ($a = -0.5$) across all four channels $(R, G, B, A)$, rounded via $\lfloor \operatorname{clamp}(v, 0, 255) + 0.5 \rfloor$.

### 9.3 Arbitrary-Angle Rotation (`Rotate`)
For clockwise rotation angle $\theta = \text{angleDegrees} \cdot \frac{\pi}{180}$:
- Multiples of $90^\circ$ within $10^{-9}$ after modulo $360^\circ$ fast-path directly to `Clone`, `Rotate90`, `Rotate180`, or `Rotate270` when `expand` is true, `W_{\text{src}} = H_{\text{src}}`, or angle $\equiv 0^\circ / 180^\circ$.
- When `expand` is true, output dimensions bound the rotated pixel rectangle:
  $$
  W_{\text{dst}} = \max\!\left(1,\; \lceil |W_{\text{src}} \cos\theta| + |H_{\text{src}} \sin\theta| \rceil\right), \qquad
  H_{\text{dst}} = \max\!\left(1,\; \lceil |W_{\text{src}} \sin\theta| + |H_{\text{src}} \cos\theta| \rceil\right)
  $$
  When `expand` is false, $W_{\text{dst}} = W_{\text{src}}$ and $H_{\text{dst}} = H_{\text{src}}$.
- Inverse mapping aligns output center $(c_{x,\text{out}}, c_{y,\text{out}}) = \left(\frac{W_{\text{dst}} - 1}{2}, \frac{H_{\text{dst}} - 1}{2}\right)$ to input center $(c_{x,\text{in}}, c_{y,\text{in}}) = \left(\frac{W_{\text{src}} - 1}{2}, \frac{H_{\text{src}} - 1}{2}\right)$:
  $$
  \begin{bmatrix} x_{\text{src}} - c_{x,\text{in}} \\ y_{\text{src}} - c_{y,\text{in}} \end{bmatrix}
  =
  \begin{bmatrix} \cos\theta & \sin\theta \\ -\sin\theta & \cos\theta \end{bmatrix}
  \begin{bmatrix} d_x - c_{x,\text{out}} \\ d_y - c_{y,\text{out}} \end{bmatrix}
  $$

### 9.4 Shear / Skew (`Shear`)
Given shear angles $\alpha_x, \alpha_y \in (-89^\circ, 89^\circ)$ with $k_x = \tan(\alpha_x \frac{\pi}{180})$, $k_y = \tan(\alpha_y \frac{\pi}{180})$, and $\Delta = 1 - k_x k_y \neq 0$, the forward centered shear is $x' = x + k_x y$, $y' = y + k_y x$:
- When `expand` is true:
  $$
  W_{\text{dst}} = \max\!\left(1,\; \lceil W_{\text{src}} + |k_x|\,H_{\text{src}} \rceil\right), \qquad
  H_{\text{dst}} = \max\!\left(1,\; \lceil H_{\text{src}} + |k_y|\,W_{\text{src}} \rceil\right)
  $$
- Inverse mapping around $(c_{x,\text{in}}, c_{y,\text{in}})$ and $(c_{x,\text{out}}, c_{y,\text{out}})$:
  $$
  \begin{bmatrix} x_{\text{src}} - c_{x,\text{in}} \\ y_{\text{src}} - c_{y,\text{in}} \end{bmatrix}
  =
  \frac{1}{1 - k_x k_y}
  \begin{bmatrix} 1 & -k_x \\ -k_y & 1 \end{bmatrix}
  \begin{bmatrix} d_x - c_{x,\text{out}} \\ d_y - c_{y,\text{out}} \end{bmatrix}
  $$

---

## 10. ASCII Art Conversion (`AsciiConverter`)

Given `BlockSize` $b = \max(1, \text{BlockSize})$ and `FontAspectRatio` $\rho \in [0.1, 4.0]$ (default $0.47$):

$$
W_{\text{blk}} = \left\lfloor \frac{W}{b} \right\rfloor, \qquad
H_{\text{blk}} = \left\lceil W_{\text{blk}} \cdot \frac{H}{W} \cdot \rho \right\rceil
$$

For each character row $y \in \{0, \dots, H_{\text{blk}} - 1\}$, let $s_y = H / H_{\text{blk}}$, $y_0 = \min(\lfloor y \cdot s_y \rfloor, H - 1)$, $y_1 = \operatorname{clamp}(\lceil (y + 1) \cdot s_y \rceil, y_0 + 1, H)$. Each cell $(x, y)$ averages Q15 Rec. 601 luminance over $(y_1 - y_0) \times b$ pixels:

$$
\bar{Y} = \left\lfloor \frac{\left(\sum_{p \in \text{cell}} \left\lfloor \frac{9798 R_p + 19235 G_p + 3736 B_p}{32768} \right\rfloor\right) + \lfloor n / 2 \rfloor}{n} \right\rfloor, \qquad n = (y_1 - y_0) \cdot b
$$

If `Invert` is true, $\bar{Y} \leftarrow 255 - \bar{Y}$. The character is selected from the ramp of length $L$ via a 256-entry LUT:

$$
\text{idx}(\bar{Y}) = \operatorname{round}\!\left(\frac{\bar{Y}}{255} (L - 1)\right)
$$

Ramps (`AsciiCharacterRamps`):
- `Binary` ($L = 2$): `"# "`
- `Simple` ($L = 10$): `"#@%=+*:-. "`
- `Full` ($L = 66$): `"$@BPWMQHDkhqdpbwmZ0OLCJUYXzcvunxrjft/\\|()1{}[]?-_+~<>i!lI;:,\"^`'. "`

---

## 11. References

1. **Otsu, N.** (1979). *A Threshold Selection Method from Gray-Level Histograms*. IEEE Transactions on Systems, Man, and Cybernetics, 9(1), 62–66.
2. **Ridler, T. W., & Calvard, S.** (1978). *Picture Thresholding Using an Iterative Selection Method*. IEEE Transactions on Systems, Man, and Cybernetics, 8(8), 630–632.
3. **Doyle, W.** (1962). *Operations Useful for Similarity-Invariant Pattern Recognition*. Journal of the ACM, 9(2), 259–267.
4. **Sobel, I., & Feldman, G.** (1968). *A 3×3 Isotropic Gradient Operator for Image Processing*. Stanford Artificial Intelligence Project (SAIL).
5. **Perreault, S., & Hébert, P.** (2007). *Median Filtering in Constant Time*. IEEE Transactions on Image Processing, 16(9), 2389–2394.
6. **Box, G. E. P., & Muller, M. E.** (1958). *A Note on the Generation of Random Normal Deviates*. The Annals of Mathematical Statistics, 29(2), 610–611.
7. **Blackman, D., & Vigna, S.** (2021). *Scrambled Linear Pseudorandom Number Generators*. ACM Transactions on Mathematical Software, 47(4), Article 36 (`xoshiro128+` / `xoroshiro128++`).
8. **Catmull, E., & Rom, R.** (1974). *A Class of Local Interpolating Splines*. Computer Aided Geometric Design, 317–326.
9. **Keys, R. G.** (1981). *Cubic Convolution Interpolation for Digital Image Processing*. IEEE Transactions on Acoustics, Speech, and Signal Processing, 29(6), 1153–1160.
10. **ITU-R Recommendation BT.601-7** (2011). *Studio encoding parameters of digital television for standard 4:3 and wide-screen 16:9 aspect ratios*.
11. **Tomasi, C., & Manduchi, R.** (1998). *Bilateral Filtering for Gray and Color Images*. Proceedings of the Sixth International Conference on Computer Vision (ICCV), 839–846.
