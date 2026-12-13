using System.Numerics;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests;

public class ImageTransformerTests
{
    public static TheoryData<int, int> OrthogonalDimensions => new()
    {
        { 1, 1 },
        { 1, 7 },
        { 7, 1 },
        { 3, 5 },
        { 8, 8 },
        { 9, 7 },
        { 15, 17 },
        { 16, 16 },
        { 17, 13 },
        { 33, 19 },
        { 65, 33 },
        { 300, 260 },
        { 257, 259 },
        { 70_000, 2 },
        { 2, 70_000 }
    };

    [Fact]
    public void OrthogonalMethods_NullSource_ThrowArgumentNullException()
    {
        ImageBuffer nullBuf = null!;

        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Flip(nullBuf, FlipMode.Horizontal));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Rotate90(nullBuf));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Rotate180(nullBuf));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Rotate270(nullBuf));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Transpose(nullBuf));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.AntiTranspose(nullBuf));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Rotate(nullBuf, 45.0));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.Shear(nullBuf, 10.0));
        Assert.Throws<ArgumentNullException>(() => ImageTransformer.TransformAffine(nullBuf, Matrix3x2.Identity));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    public void AllTransforms_EmptySource_ReturnsSameInstance(int width, int height)
    {
        var empty = ImageBuffer.Create(width, height);

        Assert.Same(empty, ImageTransformer.Flip(empty, FlipMode.Horizontal));
        Assert.Same(empty, ImageTransformer.Flip(empty, FlipMode.Vertical));
        Assert.Same(empty, ImageTransformer.Flip(empty, FlipMode.Both));
        Assert.Same(empty, ImageTransformer.Rotate90(empty));
        Assert.Same(empty, ImageTransformer.Rotate180(empty));
        Assert.Same(empty, ImageTransformer.Rotate270(empty));
        Assert.Same(empty, ImageTransformer.Transpose(empty));
        Assert.Same(empty, ImageTransformer.AntiTranspose(empty));
        Assert.Same(empty, ImageTransformer.Rotate(empty, 35.0));
        Assert.Same(empty, ImageTransformer.Shear(empty, 15.0, -5.0));
        Assert.Same(empty, ImageTransformer.TransformAffine(empty, Matrix3x2.Identity));
    }

    [Theory]
    [InlineData(FlipMode.Horizontal)]
    [InlineData(FlipMode.Vertical)]
    [InlineData(FlipMode.Both)]
    public void Flip_OutOfPlace_DoesNotMutateSourceAndMatchesInPlace(FlipMode mode)
    {
        var source = TestImageFactory.CreateNoise(65, 33, seed: 404);
        var snapshot = TestImageFactory.Clone(source);

        var flipped = ImageTransformer.Flip(source, mode);
        Assert.NotSame(source, flipped);
        Assert.Equal(snapshot.Pixels, source.Pixels);

        snapshot.Flip(mode);
        Assert.Equal(snapshot.Pixels, flipped.Pixels);
    }

    [Fact]
    public void Flip_InvalidMode_ThrowsArgumentOutOfRangeException()
    {
        var source = TestImageFactory.CreateSolid(4, 4, new PixelData(1, 2, 3, 255));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Flip(source, (FlipMode)42));
    }

    [Theory]
    [MemberData(nameof(OrthogonalDimensions))]
    public void OrthogonalTransforms_MatchExactScalarOraclesAndGroupIdentities(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: width * 97 + height);
        int w = source.Width;
        int h = source.Height;

        var r90 = ImageTransformer.Rotate90(source);
        var r180 = ImageTransformer.Rotate180(source);
        var r270 = ImageTransformer.Rotate270(source);
        var tr = ImageTransformer.Transpose(source);
        var anti = ImageTransformer.AntiTranspose(source);

        Assert.Equal(h, r90.Width);
        Assert.Equal(w, r90.Height);
        Assert.Equal(w, r180.Width);
        Assert.Equal(h, r180.Height);
        Assert.Equal(h, r270.Width);
        Assert.Equal(w, r270.Height);
        Assert.Equal(h, tr.Width);
        Assert.Equal(w, tr.Height);
        Assert.Equal(h, anti.Width);
        Assert.Equal(w, anti.Height);

        // Verify exact coordinate formulas (including alpha)
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                PixelData p = source.Pixels[y * w + x];
                Assert.Equal(p, r90.Pixels[x * h + (h - 1 - y)]);
                Assert.Equal(p, r180.Pixels[(h - 1 - y) * w + (w - 1 - x)]);
                Assert.Equal(p, r270.Pixels[(w - 1 - x) * h + y]);
                Assert.Equal(p, tr.Pixels[x * h + y]);
                Assert.Equal(p, anti.Pixels[(w - 1 - x) * h + (h - 1 - y)]);
            }
        }

        // Group / composition identities (tested on smaller and medium sizes, and skip extra passes on 70k strips only if huge — 70k*2 is only 140k pixels, very fast!)
        var r90x2 = ImageTransformer.Rotate90(r90);
        var r90x3 = ImageTransformer.Rotate90(r90x2);
        var r90x4 = ImageTransformer.Rotate90(r90x3);
        Assert.Equal(r180.Pixels, r90x2.Pixels);
        Assert.Equal(r270.Pixels, r90x3.Pixels);
        Assert.Equal(source.Pixels, r90x4.Pixels);

        Assert.Equal(source.Pixels, ImageTransformer.Rotate180(r180).Pixels);
        Assert.Equal(source.Pixels, ImageTransformer.Rotate270(r90).Pixels);
        Assert.Equal(source.Pixels, ImageTransformer.Transpose(tr).Pixels);
        Assert.Equal(source.Pixels, ImageTransformer.AntiTranspose(anti).Pixels);

        // Rotate90 == Transpose + FlipHorizontal
        var trThenFlipH = ImageTransformer.Flip(tr, FlipMode.Horizontal);
        Assert.Equal(r90.Pixels, trThenFlipH.Pixels);

        // Rotate270 == Transpose + FlipVertical
        var trThenFlipV = ImageTransformer.Flip(tr, FlipMode.Vertical);
        Assert.Equal(r270.Pixels, trThenFlipV.Pixels);

        // AntiTranspose == Transpose + Rotate180
        var trThen180 = ImageTransformer.Rotate180(tr);
        Assert.Equal(anti.Pixels, trThen180.Pixels);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    [InlineData(360.0)]
    [InlineData(-90.0)]
    [InlineData(-180.0)]
    [InlineData(-270.0)]
    [InlineData(450.0)]
    [InlineData(90.0 + 1e-10)]
    public void Rotate_Exact90DegreeMultiples_MatchLosslessTransforms(double angle)
    {
        var source = TestImageFactory.CreateNoise(47, 31, seed: 555);
        var rotated = ImageTransformer.Rotate(source, angle);

        double norm = ((angle % 360.0) + 360.0) % 360.0;
        if (Math.Abs(norm - 360.0) < 1e-9 || Math.Abs(norm) < 1e-9)
        {
            Assert.NotSame(source, rotated);
            Assert.Equal(source.Width, rotated.Width);
            Assert.Equal(source.Height, rotated.Height);
            Assert.Equal(source.Pixels, rotated.Pixels);
        }
        else if (Math.Abs(norm - 90.0) < 1e-9)
        {
            var expected = ImageTransformer.Rotate90(source);
            Assert.Equal(expected.Width, rotated.Width);
            Assert.Equal(expected.Height, rotated.Height);
            Assert.Equal(expected.Pixels, rotated.Pixels);
        }
        else if (Math.Abs(norm - 180.0) < 1e-9)
        {
            var expected = ImageTransformer.Rotate180(source);
            Assert.Equal(expected.Width, rotated.Width);
            Assert.Equal(expected.Height, rotated.Height);
            Assert.Equal(expected.Pixels, rotated.Pixels);
        }
        else if (Math.Abs(norm - 270.0) < 1e-9)
        {
            var expected = ImageTransformer.Rotate270(source);
            Assert.Equal(expected.Width, rotated.Width);
            Assert.Equal(expected.Height, rotated.Height);
            Assert.Equal(expected.Pixels, rotated.Pixels);
        }
    }

    [Fact]
    public void Rotate_NonSquare90WithExpandFalse_PreservesDimensionsAndFillsMargins()
    {
        var fg = new PixelData(200, 100, 50, 220);
        var bg = new PixelData(10, 20, 30, 40);
        var source = TestImageFactory.CreateSolid(40, 20, fg);

        var rotated = ImageTransformer.Rotate(source, 90.0, ResizeMode.NearestNeighbor, expand: false, background: bg);

        Assert.Equal(40, rotated.Width);
        Assert.Equal(20, rotated.Height);

        // Left/right margins outside centered 20x20 overlap are background; center is fg
        Assert.Equal(bg, rotated.Pixels[0]);
        Assert.Equal(bg, rotated.Pixels[39]);
        Assert.Equal(fg, rotated.Pixels[10 * 40 + 20]);
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    [InlineData(ResizeMode.Area)]
    public void Rotate_45Degrees_PreservesSolidInteriorAndFillsBackground(ResizeMode mode)
    {
        var fg = new PixelData(42, 128, 210, 190);
        var bg = new PixelData(9, 18, 27, 36);
        var source = TestImageFactory.CreateSolid(60, 40, fg);

        var expanded = ImageTransformer.Rotate(source, 45.0, mode, expand: true, background: bg);
        double rad = 45.0 * Math.PI / 180.0;
        int expectedW = (int)Math.Ceiling(Math.Abs(60 * Math.Cos(rad)) + Math.Abs(40 * Math.Sin(rad)));
        int expectedH = (int)Math.Ceiling(Math.Abs(60 * Math.Sin(rad)) + Math.Abs(40 * Math.Cos(rad)));
        Assert.Equal(expectedW, expanded.Width);
        Assert.Equal(expectedH, expanded.Height);

        // Extreme corners of expanded canvas are strictly outside the rotated rectangle
        Assert.Equal(bg, expanded.Pixels[0]);
        Assert.Equal(bg, expanded.Pixels[expanded.Width - 1]);
        Assert.Equal(bg, expanded.Pixels[(expanded.Height - 1) * expanded.Width]);
        Assert.Equal(bg, expanded.Pixels[^1]);

        // Every pixel is strictly either exact fg or exact bg (no dark fringe or alpha corruption)
        int fgCount = 0;
        foreach (PixelData p in expanded.Pixels)
        {
            Assert.True(p == fg || p == bg, $"Unexpected pixel {p} in rotated solid image.");
            if (p == fg)
                fgCount++;
        }
        Assert.True(fgCount > 2000);

        // expand = false keeps source dimensions and fills corners with bg while keeping center fg
        var cropped = ImageTransformer.Rotate(source, 45.0, mode, expand: false, background: bg);
        Assert.Equal(60, cropped.Width);
        Assert.Equal(40, cropped.Height);
        Assert.Equal(bg, cropped.Pixels[0]);
        Assert.Equal(fg, cropped.Pixels[20 * 60 + 30]);
    }

    [Fact]
    public void Rotate_AreaMode_MatchesBilinearIdentically()
    {
        var source = TestImageFactory.CreateGradient(64, 48);
        var bg = new PixelData(5, 10, 15, 255);

        var bilinear = ImageTransformer.Rotate(source, 33.5, ResizeMode.Bilinear, expand: true, background: bg);
        var area = ImageTransformer.Rotate(source, 33.5, ResizeMode.Area, expand: true, background: bg);

        Assert.Equal(bilinear.Width, area.Width);
        Assert.Equal(bilinear.Height, area.Height);
        Assert.Equal(bilinear.Pixels, area.Pixels);
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    public void Rotate_ParallelPath_PreservesSolidInteriorAndIsDeterministic(ResizeMode mode)
    {
        var fg = new PixelData(120, 60, 240, 200);
        var bg = new PixelData(0, 0, 0, 0);
        var source = TestImageFactory.CreateSolid(300, 260, fg);

        var rot1 = ImageTransformer.Rotate(source, 27.5, mode, expand: true, background: bg);
        var rot2 = ImageTransformer.Rotate(source, 27.5, mode, expand: true, background: bg);

        Assert.True(rot1.Width * rot1.Height > PixelOperations.ParallelPixelThreshold);
        Assert.Equal(rot1.Pixels, rot2.Pixels);
        Assert.All(rot1.Pixels, p => Assert.True(p == fg || p == bg));
        Assert.Equal(fg, rot1.Pixels[(rot1.Height / 2) * rot1.Width + (rot1.Width / 2)]);
        Assert.Equal(bg, rot1.Pixels[0]);
    }

    [Fact]
    public void Rotate_1x1EdgeCase_HandlesExpandTrueAndFalse()
    {
        var pixel = new PixelData(11, 22, 33, 44);
        var single = TestImageFactory.CreateSolid(1, 1, pixel);

        Assert.Equal(pixel, ImageTransformer.Rotate(single, 0.0).Pixels[0]);
        Assert.Equal(pixel, ImageTransformer.Rotate(single, 90.0).Pixels[0]);
        Assert.Equal(pixel, ImageTransformer.Rotate(single, 180.0).Pixels[0]);
        Assert.Equal(pixel, ImageTransformer.Rotate(single, 270.0).Pixels[0]);

        var kept = ImageTransformer.Rotate(single, 45.0, ResizeMode.Bilinear, expand: false);
        Assert.Equal(1, kept.Width);
        Assert.Equal(1, kept.Height);
        Assert.Equal(pixel, kept.Pixels[0]);
    }

    [Fact]
    public void Rotate_InvalidArguments_Throw()
    {
        var source = TestImageFactory.CreateSolid(8, 8, new PixelData(10, 20, 30, 255));

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Rotate(source, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Rotate(source, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Rotate(source, double.NegativeInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Rotate(source, 15.0, (ResizeMode)99));
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    public void Shear_ZeroAndNonZeroAngles_PreserveSolidAndMatchDimensions(ResizeMode mode)
    {
        var fg = new PixelData(70, 140, 210, 180);
        var bg = new PixelData(2, 4, 6, 8);
        var source = TestImageFactory.CreateSolid(60, 40, fg);

        var identity = ImageTransformer.Shear(source, 0.0, 0.0, mode, expand: true, background: bg);
        Assert.NotSame(source, identity);
        Assert.Equal(source.Width, identity.Width);
        Assert.Equal(source.Height, identity.Height);
        Assert.Equal(source.Pixels, identity.Pixels);

        double ax = 20.0;
        double ay = -10.0;
        var sheared = ImageTransformer.Shear(source, ax, ay, mode, expand: true, background: bg);
        double kx = Math.Tan(ax * Math.PI / 180.0);
        double ky = Math.Tan(ay * Math.PI / 180.0);
        int expectedW = (int)Math.Ceiling(60 + Math.Abs(kx) * 40);
        int expectedH = (int)Math.Ceiling(40 + Math.Abs(ky) * 60);
        Assert.Equal(expectedW, sheared.Width);
        Assert.Equal(expectedH, sheared.Height);

        Assert.All(sheared.Pixels, p => Assert.True(p == fg || p == bg));
        Assert.Equal(fg, sheared.Pixels[(sheared.Height / 2) * sheared.Width + (sheared.Width / 2)]);
        Assert.Equal(bg, sheared.Pixels[0]);

        var cropped = ImageTransformer.Shear(source, ax, 0.0, mode, expand: false, background: bg);
        Assert.Equal(60, cropped.Width);
        Assert.Equal(40, cropped.Height);
        // Positive horizontal shear x' = x + kx*y shifts top-right and bottom-left outside
        Assert.Equal(bg, cropped.Pixels[59]);
        Assert.Equal(bg, cropped.Pixels[39 * 60]);
        Assert.Equal(fg, cropped.Pixels[0]);
        Assert.Equal(fg, cropped.Pixels[20 * 60 + 30]);
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    public void RotateAndShear_GradientImages_MatchScalarReferenceOracle(ResizeMode mode)
    {
        var source = TestImageFactory.CreateNoise(41, 29, seed: 909);
        var bg = new PixelData(13, 27, 41, 55);

        // Rotate 32.5 deg (non-trivial angle, exercises both SIMD interior and clamped border)
        double angle = 32.5;
        var actualRot = ImageTransformer.Rotate(source, angle, mode, expand: true, background: bg);
        (double sin, double cos) = Math.SinCos(angle * Math.PI / 180.0);
        double cxIn = (source.Width - 1) * 0.5;
        double cyIn = (source.Height - 1) * 0.5;
        double cxOut = (actualRot.Width - 1) * 0.5;
        double cyOut = (actualRot.Height - 1) * 0.5;
        var expectedRot = ReferenceResampleAffine(
            source,
            actualRot.Width,
            actualRot.Height,
            cos,
            -sin,
            sin,
            cos,
            cxIn - cxOut * cos - cyOut * sin,
            cyIn + cxOut * sin - cyOut * cos,
            mode,
            bg);

        Assert.True(TestImageFactory.Compare(expectedRot, actualRot).MaxChannelDelta <= 1);

        // Shear (18 deg, -11 deg)
        double kx = Math.Tan(18.0 * Math.PI / 180.0);
        double ky = Math.Tan(-11.0 * Math.PI / 180.0);
        double invDet = 1.0 / (1.0 - kx * ky);
        var actualShear = ImageTransformer.Shear(source, 18.0, -11.0, mode, expand: true, background: bg);
        double scxOut = (actualShear.Width - 1) * 0.5;
        double scyOut = (actualShear.Height - 1) * 0.5;
        var expectedShear = ReferenceResampleAffine(
            source,
            actualShear.Width,
            actualShear.Height,
            invDet,
            -ky * invDet,
            -kx * invDet,
            invDet,
            cxIn - invDet * (scxOut - kx * scyOut),
            cyIn - invDet * (-ky * scxOut + scyOut),
            mode,
            bg);

        Assert.True(TestImageFactory.Compare(expectedShear, actualShear).MaxChannelDelta <= 1);
    }

    private static ImageBuffer ReferenceResampleAffine(
        ImageBuffer source,
        int dstW,
        int dstH,
        double invM11,
        double invM12,
        double invM21,
        double invM22,
        double invM31,
        double invM32,
        ResizeMode mode,
        PixelData background)
    {
        var dst = ImageBuffer.CreateUninitialized(dstW, dstH);
        int srcW = source.Width;
        int srcH = source.Height;

        for (int dy = 0; dy < dstH; dy++)
        {
            for (int dx = 0; dx < dstW; dx++)
            {
                double sx = dx * invM11 + dy * invM21 + invM31;
                double sy = dx * invM12 + dy * invM22 + invM32;

                if (sx < -0.5 || sx > srcW - 0.5 || sy < -0.5 || sy > srcH - 0.5)
                {
                    dst.Pixels[dy * dstW + dx] = background;
                    continue;
                }

                if (mode == ResizeMode.NearestNeighbor)
                {
                    int ix = Math.Clamp((int)Math.Floor(sx + 0.5), 0, srcW - 1);
                    int iy = Math.Clamp((int)Math.Floor(sy + 0.5), 0, srcH - 1);
                    dst.Pixels[dy * dstW + dx] = source.Pixels[iy * srcW + ix];
                }
                else if (mode == ResizeMode.Bilinear)
                {
                    int x0 = (int)Math.Floor(sx);
                    int y0 = (int)Math.Floor(sy);
                    double fx = sx - x0;
                    double fy = sy - y0;
                    int cx0 = Math.Clamp(x0, 0, srcW - 1);
                    int cx1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                    int cy0 = Math.Clamp(y0, 0, srcH - 1);
                    int cy1 = Math.Clamp(y0 + 1, 0, srcH - 1);

                    PixelData p00 = source.Pixels[cy0 * srcW + cx0];
                    PixelData p10 = source.Pixels[cy0 * srcW + cx1];
                    PixelData p01 = source.Pixels[cy1 * srcW + cx0];
                    PixelData p11 = source.Pixels[cy1 * srcW + cx1];

                    dst.Pixels[dy * dstW + dx] = new PixelData(
                        ClampRound(Lerp(Lerp(p00.R, p10.R, fx), Lerp(p01.R, p11.R, fx), fy)),
                        ClampRound(Lerp(Lerp(p00.G, p10.G, fx), Lerp(p01.G, p11.G, fx), fy)),
                        ClampRound(Lerp(Lerp(p00.B, p10.B, fx), Lerp(p01.B, p11.B, fx), fy)),
                        ClampRound(Lerp(Lerp(p00.A, p10.A, fx), Lerp(p01.A, p11.A, fx), fy)));
                }
                else
                {
                    int xBase = (int)Math.Floor(sx);
                    int yBase = (int)Math.Floor(sy);
                    double tx = sx - xBase;
                    double ty = sy - yBase;

                    double r = 0, g = 0, b = 0, a = 0;
                    for (int ry = -1; ry <= 2; ry++)
                    {
                        double wy = CatmullRom(Math.Abs(ry - ty));
                        int cy = Math.Clamp(yBase + ry, 0, srcH - 1);
                        for (int rx = -1; rx <= 2; rx++)
                        {
                            double wx = CatmullRom(Math.Abs(rx - tx));
                            int cx = Math.Clamp(xBase + rx, 0, srcW - 1);
                            double w = wx * wy;
                            PixelData p = source.Pixels[cy * srcW + cx];
                            r += p.R * w;
                            g += p.G * w;
                            b += p.B * w;
                            a += p.A * w;
                        }
                    }

                    dst.Pixels[dy * dstW + dx] = new PixelData(
                        ClampRound(r),
                        ClampRound(g),
                        ClampRound(b),
                        ClampRound(a));
                }
            }
        }

        return dst;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double CatmullRom(double x)
    {
        if (x < 1.0)
            return ((1.5 * x - 2.5) * x) * x + 1.0;
        if (x < 2.0)
            return ((-0.5 * x + 2.5) * x - 4.0) * x + 2.0;
        return 0.0;
    }

    private static byte ClampRound(double v) => (byte)(Math.Clamp(v, 0.0, 255.0) + 0.5);

    [Fact]
    public void Shear_ParallelPath_WorksAndPreservesAlpha()
    {
        var fg = new PixelData(55, 110, 165, 210);
        var bg = new PixelData(0, 0, 0, 0);
        var source = TestImageFactory.CreateSolid(300, 260, fg);

        var sheared = ImageTransformer.Shear(source, 15.0, -5.0, ResizeMode.Bilinear, expand: true, background: bg);

        Assert.True(sheared.Width * sheared.Height > PixelOperations.ParallelPixelThreshold);
        Assert.All(sheared.Pixels, p => Assert.True(p == fg || p == bg));
    }

    [Fact]
    public void Shear_InvalidAnglesAndModes_Throw()
    {
        var source = TestImageFactory.CreateSolid(8, 8, new PixelData(1, 2, 3, 255));

        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 89.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, -89.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 95.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 10.0, 89.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 10.0, -89.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 10.0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.Shear(source, 10.0, 0.0, (ResizeMode)99));
        Assert.Throws<ArgumentException>(() => ImageTransformer.Shear(source, 45.0, 45.0));
    }

    [Theory]
    [InlineData(ResizeMode.NearestNeighbor)]
    [InlineData(ResizeMode.Bilinear)]
    [InlineData(ResizeMode.Bicubic)]
    public void TransformAffine_IdentityAndTranslationAndScale_MatchExactExpectations(ResizeMode mode)
    {
        var source = TestImageFactory.CreateGradient(33, 25);

        // Identity preserves every pixel bit-for-bit
        var ident = ImageTransformer.TransformAffine(source, Matrix3x2.Identity, mode: mode);
        Assert.NotSame(source, ident);
        Assert.Equal(source.Width, ident.Width);
        Assert.Equal(source.Height, ident.Height);
        Assert.Equal(source.Pixels, ident.Pixels);

        // Integer translation shifts pixels exactly and fills margins with background
        var bg = new PixelData(7, 14, 21, 255);
        var translated = ImageTransformer.TransformAffine(
            source,
            Matrix3x2.CreateTranslation(5, 3),
            mode: mode,
            background: bg);

        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                PixelData expected = (x >= 5 && y >= 3)
                    ? source.Pixels[(y - 3) * source.Width + (x - 5)]
                    : bg;
                Assert.Equal(expected, translated.Pixels[y * source.Width + x]);
            }
        }

        // 2x scaling with explicit output dimensions
        var solidColor = new PixelData(80, 160, 240, 175);
        var solid = TestImageFactory.CreateSolid(20, 15, solidColor);
        var scaled = ImageTransformer.TransformAffine(
            solid,
            Matrix3x2.CreateScale(2.0f, 2.0f),
            outputWidth: 40,
            outputHeight: 30,
            mode: mode,
            background: bg);
        Assert.Equal(40, scaled.Width);
        Assert.Equal(30, scaled.Height);
        Assert.All(scaled.Pixels, p => Assert.Equal(solidColor, p));
    }

    [Fact]
    public void TransformAffine_CenteredRotationMatrix_MatchesRotate()
    {
        var source = TestImageFactory.CreateGradient(64, 48);
        var bg = new PixelData(10, 20, 30, 255);
        float angleDeg = 35.0f;
        float rad = angleDeg * MathF.PI / 180.0f;
        var center = new Vector2((source.Width - 1) * 0.5f, (source.Height - 1) * 0.5f);

        Matrix3x2 matrix = Matrix3x2.CreateRotation(rad, center);

        var viaAffine = ImageTransformer.TransformAffine(source, matrix, mode: ResizeMode.Bilinear, background: bg);
        var viaRotate = ImageTransformer.Rotate(source, angleDeg, ResizeMode.Bilinear, expand: false, background: bg);

        var metrics = TestImageFactory.Compare(viaRotate, viaAffine);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Affine vs Rotate max delta: {metrics.MaxChannelDelta}");
    }

    [Fact]
    public void TransformAffine_ParallelPath_WorksCleanly()
    {
        var source = TestImageFactory.CreateNoise(300, 260, seed: 808);
        var bg = new PixelData(0, 0, 0, 255);
        var matrix = Matrix3x2.CreateTranslation(10, -8);

        var dst = ImageTransformer.TransformAffine(source, matrix, 320, 280, ResizeMode.Bilinear, bg);

        Assert.Equal(320, dst.Width);
        Assert.Equal(280, dst.Height);
        Assert.Equal(bg, dst.Pixels[0]);
        Assert.Equal(source.Pixels[10 * 300 + 5], dst.Pixels[(10 - 8) * 320 + (5 + 10)]);
    }

    [Fact]
    public void TransformAffine_SingularOrNonFiniteOrInvalidArgs_Throw()
    {
        var source = TestImageFactory.CreateSolid(8, 8, new PixelData(1, 2, 3, 255));

        Assert.Throws<ArgumentException>(() => ImageTransformer.TransformAffine(source, default));
        Assert.Throws<ArgumentException>(() => ImageTransformer.TransformAffine(source, new Matrix3x2(1, 2, 2, 4, 0, 0)));
        Assert.Throws<ArgumentException>(() => ImageTransformer.TransformAffine(source, new Matrix3x2(float.NaN, 0, 0, 1, 0, 0)));
        Assert.Throws<ArgumentException>(() => ImageTransformer.TransformAffine(source, new Matrix3x2(1, 0, 0, float.PositiveInfinity, 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.TransformAffine(source, Matrix3x2.Identity, outputWidth: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.TransformAffine(source, Matrix3x2.Identity, outputHeight: -3));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageTransformer.TransformAffine(source, Matrix3x2.Identity, mode: (ResizeMode)99));
    }

    [Fact]
    public void TransformAffine_ReflectionMatrix_MatchesHorizontalFlip()
    {
        var source = TestImageFactory.CreateNoise(43, 29, seed: 616);
        var center = new Vector2((source.Width - 1) * 0.5f, (source.Height - 1) * 0.5f);
        Matrix3x2 reflectX = Matrix3x2.CreateScale(-1.0f, 1.0f, center);

        var actual = ImageTransformer.TransformAffine(source, reflectX, mode: ResizeMode.NearestNeighbor);
        var expected = ImageTransformer.Flip(source, FlipMode.Horizontal);

        Assert.Equal(expected.Pixels, actual.Pixels);
    }
}
