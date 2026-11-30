using PixelSimd.Filters;
using PixelSimd.Filters.Convolution;
using PixelSimd.Tests.TestHelpers;
using Xunit;

namespace PixelSimd.Tests.Quality;

public class NewFiltersOracleTests
{
    public static TheoryData<int, int> OddAndDiverseResolutions => new()
    {
        { 1, 1 },
        { 2, 2 },
        { 7, 5 },
        { 17, 13 },
        { 63, 31 },
        { 127, 65 },
        { 319, 241 }
    };

    public static TheoryData<int, int> OracleResolutions => new()
    {
        { 17, 13 },
        { 127, 65 },
        { 640, 480 }
    };

    private static IEnumerable<IFilter> CreateNewFilters()
    {
        yield return new BrightnessContrastFilter { Brightness = 25, Contrast = 1.35 };
        yield return new SharpenFilter();
        yield return new SobelEdgeFilter();
    }

    [Fact]
    public void NewFilters_OnEmptyAndTinyBuffers_DoNotThrow()
    {
        foreach (var filter in CreateNewFilters())
        {
            var empty = new ImageBuffer(0, 0, []);
            filter.Apply(empty);
            Assert.Empty(empty.Pixels);

            var tiny1 = TestImageFactory.CreateNoise(1, 1, seed: 11);
            var tiny1Copy = TestImageFactory.Clone(tiny1);
            filter.Apply(tiny1);
            if (filter is SharpenFilter)
                Assert.Equal(tiny1Copy.Pixels, tiny1.Pixels); // 5c - 4c = c on 1x1 under Clamp
            else if (filter is SobelEdgeFilter)
                Assert.Equal(new PixelData(0, 0, 0, tiny1Copy.Pixels[0].A), tiny1.Pixels[0]);

            var tiny2 = TestImageFactory.CreateNoise(2, 2, seed: 12);
            var tiny2Copy = TestImageFactory.Clone(tiny2);
            filter.Apply(tiny2);
            Assert.Equal(tiny2Copy.Pixels.Length, tiny2.Pixels.Length);
            for (int i = 0; i < tiny2Copy.Pixels.Length; i++)
                Assert.Equal(tiny2Copy.Pixels[i].A, tiny2.Pixels[i].A);
        }
    }

    [Theory]
    [MemberData(nameof(OddAndDiverseResolutions))]
    public void NewFilters_PreserveAlphaChannel(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 123);

        foreach (var filter in CreateNewFilters())
        {
            var actual = TestImageFactory.Clone(source);
            filter.Apply(actual);

            for (int i = 0; i < source.Pixels.Length; i++)
            {
                Assert.Equal(source.Pixels[i].A, actual.Pixels[i].A);
            }
        }
    }

    [Theory]
    [MemberData(nameof(OddAndDiverseResolutions))]
    public void NewFilters_AreDeterministic_AcrossRepeatedRuns(int width, int height)
    {
        var source = TestImageFactory.CreateGradient(width, height);

        foreach (var filter in CreateNewFilters())
        {
            var run1 = TestImageFactory.Clone(source);
            var run2 = TestImageFactory.Clone(source);

            filter.Apply(run1);
            filter.Apply(run2);

            Assert.Equal(run1.Pixels, run2.Pixels);
        }
    }

    [Fact]
    public void BrightnessContrastFilter_DefaultValues_AreNoOp_AndPropertiesClamp()
    {
        var source = TestImageFactory.CreateNoise(65, 33, seed: 5);
        var actual = TestImageFactory.Clone(source);
        var filter = new BrightnessContrastFilter();

        filter.Apply(actual);
        Assert.Equal(source.Pixels, actual.Pixels);

        filter.Brightness = 999;
        Assert.Equal(255, filter.Brightness);
        filter.Brightness = -999;
        Assert.Equal(-255, filter.Brightness);
        filter.Contrast = 10.0;
        Assert.Equal(3.0, filter.Contrast);
        filter.Contrast = -2.0;
        Assert.Equal(0.0, filter.Contrast);
    }

    [Theory]
    [InlineData(17, 13, 35, 1.4)]
    [InlineData(127, 65, -45, 0.65)]
    [InlineData(640, 480, 20, 1.8)]
    public void BrightnessContrastFilter_MatchesExactReferenceOracle(int width, int height, int brightness, double contrast)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 42);
        var expected = TestImageFactory.Clone(source);
        for (int i = 0; i < expected.Pixels.Length; i++)
        {
            var p = expected.Pixels[i];
            byte r = (byte)Math.Clamp((int)Math.Round((p.R - 128) * contrast + 128 + brightness), 0, 255);
            byte g = (byte)Math.Clamp((int)Math.Round((p.G - 128) * contrast + 128 + brightness), 0, 255);
            byte b = (byte)Math.Clamp((int)Math.Round((p.B - 128) * contrast + 128 + brightness), 0, 255);
            expected.Pixels[i] = new PixelData(r, g, b, p.A);
        }

        var actual = TestImageFactory.Clone(source);
        new BrightnessContrastFilter { Brightness = brightness, Contrast = contrast }.Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.Equal(0, metrics.MaxChannelDelta);
    }

    [Theory]
    [MemberData(nameof(OracleResolutions))]
    public void SharpenFilter_MatchesExactReferenceOracle_IncludingBorders(int width, int height)
    {
        var source = TestImageFactory.CreateNoise(width, height, seed: 77);
        var expected = ReferenceSharpen3x3(source, BorderMode.Clamp);

        var actual = TestImageFactory.Clone(source);
        new SharpenFilter().Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.Equal(0, metrics.MaxChannelDelta);

        var preserveActual = TestImageFactory.Clone(source);
        new SharpenFilter(BorderMode.Preserve).Apply(preserveActual);
        AssertBordersPreserved(source, preserveActual);
    }

    [Theory]
    [MemberData(nameof(OracleResolutions))]
    public void SobelEdgeFilter_MatchesReferenceOracle_IncludingBorders(int width, int height)
    {
        var source = TestImageFactory.CreateCheckerboard(width, height, cellSize: 5);
        var expected = ReferenceSobel3x3(source, BorderMode.Reflect);

        var actual = TestImageFactory.Clone(source);
        new SobelEdgeFilter().Apply(actual);

        var metrics = TestImageFactory.Compare(expected, actual);
        Assert.True(metrics.MaxChannelDelta <= 1, $"Sobel max delta {metrics.MaxChannelDelta} exceeded 1 LSB.");

        for (int i = 0; i < actual.Pixels.Length; i++)
        {
            var p = actual.Pixels[i];
            Assert.Equal(p.R, p.G);
            Assert.Equal(p.R, p.B);
        }

        var preserveActual = TestImageFactory.Clone(source);
        new SobelEdgeFilter(BorderMode.Preserve).Apply(preserveActual);
        AssertBordersPreserved(source, preserveActual);
    }

    private static ImageBuffer ReferenceSharpen3x3(ImageBuffer source, BorderMode borderMode)
    {
        int w = source.Width;
        int h = source.Height;
        var result = TestImageFactory.Clone(source);
        int yStart = borderMode == BorderMode.Preserve ? 1 : 0;
        int yEnd = borderMode == BorderMode.Preserve ? h - 1 : h;
        int xStart = borderMode == BorderMode.Preserve ? 1 : 0;
        int xEnd = borderMode == BorderMode.Preserve ? w - 1 : w;

        for (int y = yStart; y < yEnd; y++)
        {
            int ym = ReferenceFilterOracles.MapCoord(y - 1, h, borderMode);
            int yp = ReferenceFilterOracles.MapCoord(y + 1, h, borderMode);
            for (int x = xStart; x < xEnd; x++)
            {
                int xm = ReferenceFilterOracles.MapCoord(x - 1, w, borderMode);
                int xp = ReferenceFilterOracles.MapCoord(x + 1, w, borderMode);
                var c = source.Pixels[y * w + x];
                var t = source.Pixels[ym * w + x];
                var b = source.Pixels[yp * w + x];
                var l = source.Pixels[y * w + xm];
                var r = source.Pixels[y * w + xp];

                byte rr = (byte)Math.Clamp(5 * c.R - (t.R + b.R + l.R + r.R), 0, 255);
                byte gg = (byte)Math.Clamp(5 * c.G - (t.G + b.G + l.G + r.G), 0, 255);
                byte bb = (byte)Math.Clamp(5 * c.B - (t.B + b.B + l.B + r.B), 0, 255);
                result.Pixels[y * w + x] = new PixelData(rr, gg, bb, c.A);
            }
        }

        return result;
    }

    private static ImageBuffer ReferenceSobel3x3(ImageBuffer source, BorderMode borderMode)
    {
        int w = source.Width;
        int h = source.Height;
        var result = TestImageFactory.Clone(source);
        var gray = new int[w * h];

        for (int i = 0; i < source.Pixels.Length; i++)
        {
            var p = source.Pixels[i];
            gray[i] = (int)(0.299 * p.R + 0.587 * p.G + 0.114 * p.B);
        }

        int yStart = borderMode == BorderMode.Preserve ? 1 : 0;
        int yEnd = borderMode == BorderMode.Preserve ? h - 1 : h;
        int xStart = borderMode == BorderMode.Preserve ? 1 : 0;
        int xEnd = borderMode == BorderMode.Preserve ? w - 1 : w;

        for (int y = yStart; y < yEnd; y++)
        {
            int ym = ReferenceFilterOracles.MapCoord(y - 1, h, borderMode);
            int yp = ReferenceFilterOracles.MapCoord(y + 1, h, borderMode);
            for (int x = xStart; x < xEnd; x++)
            {
                int xm = ReferenceFilterOracles.MapCoord(x - 1, w, borderMode);
                int xp = ReferenceFilterOracles.MapCoord(x + 1, w, borderMode);
                int tl = gray[ym * w + xm];
                int t = gray[ym * w + x];
                int tr = gray[ym * w + xp];
                int l = gray[y * w + xm];
                int r = gray[y * w + xp];
                int bl = gray[yp * w + xm];
                int b = gray[yp * w + x];
                int br = gray[yp * w + xp];

                int gx = -tl + tr - 2 * l + 2 * r - bl + br;
                int gy = -tl - 2 * t - tr + bl + 2 * b + br;
                byte mag = (byte)Math.Clamp((int)Math.Sqrt(gx * gx + gy * gy), 0, 255);

                byte a = source.Pixels[y * w + x].A;
                result.Pixels[y * w + x] = new PixelData(mag, mag, mag, a);
            }
        }

        return result;
    }

    private static void AssertBordersPreserved(ImageBuffer expected, ImageBuffer actual)
    {
        int w = expected.Width;
        int h = expected.Height;
        for (int x = 0; x < w; x++)
        {
            Assert.Equal(expected.Pixels[x], actual.Pixels[x]);
            Assert.Equal(expected.Pixels[(h - 1) * w + x], actual.Pixels[(h - 1) * w + x]);
        }

        for (int y = 0; y < h; y++)
        {
            Assert.Equal(expected.Pixels[y * w], actual.Pixels[y * w]);
            Assert.Equal(expected.Pixels[y * w + (w - 1)], actual.Pixels[y * w + (w - 1)]);
        }
    }
}
