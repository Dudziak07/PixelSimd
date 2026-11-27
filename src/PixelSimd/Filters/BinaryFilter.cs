using System.Runtime.CompilerServices;

namespace PixelSimd.Filters;

/// <summary>
/// Binarizes an image in place using manual, percentile, iterative mean, or Otsu thresholding.
/// </summary>
public sealed class BinaryFilter : IFilter
{
    private int[]? _lastHistogram;
    private int _lastTotalPixels;
    private bool _isSyncing;

#if NET9_0_OR_GREATER
    private readonly Lock _histogramSyncLock = new();
#else
    private readonly object _histogramSyncLock = new();
#endif

    /// <summary>
    /// Gets or sets the thresholding algorithm. Defaults to <see cref="BinarizationMethod.Manual"/>.
    /// </summary>
    public BinarizationMethod SelectedMethod { get; set; } = BinarizationMethod.Manual;

    private int _manualThreshold = 128;

    /// <summary>
    /// Gets or sets the manual luminance threshold, clamped to [0, 255]. Defaults to 128.
    /// </summary>
    public int ManualThreshold
    {
        get => _manualThreshold;
        set
        {
            int clamped = Math.Clamp(value, 0, 255);
            if (_manualThreshold != clamped)
            {
                _manualThreshold = clamped;
                SyncPercentFromThreshold(clamped);
            }
        }
    }

    private double _percentBlack = 0.5;

    /// <summary>
    /// Gets or sets the target fraction of black pixels for <see cref="BinarizationMethod.PercentBlack"/>, clamped to [0.0, 1.0]. Defaults to 0.5.
    /// </summary>
    public double PercentBlack
    {
        get => _percentBlack;
        set
        {
            double clamped = Math.Clamp(value, 0.0, 1.0);
            if (Math.Abs(_percentBlack - clamped) > 0.0001)
            {
                _percentBlack = clamped;
                SyncThresholdFromPercent(clamped);
            }
        }
    }

    /// <summary>
    /// Gets the threshold computed during the most recent <see cref="Apply"/> call. Defaults to 128.
    /// </summary>
    public int CalculatedThreshold { get; private set; } = 128;

    private void SyncPercentFromThreshold(int threshold)
    {
        if (_isSyncing || _lastHistogram == null || _lastTotalPixels == 0)
            return;

        _isSyncing = true;
        try
        {
            double newPercent = CalculatePercentFromThreshold(_lastHistogram, _lastTotalPixels, threshold);
            if (Math.Abs(_percentBlack - newPercent) > 0.0001)
                _percentBlack = newPercent;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SyncThresholdFromPercent(double percent)
    {
        if (_isSyncing || _lastHistogram == null || _lastTotalPixels == 0)
            return;

        _isSyncing = true;
        try
        {
            int newThreshold = CalculateThresholdFromPercent(_lastHistogram, _lastTotalPixels, percent);
            if (_manualThreshold != newThreshold)
                _manualThreshold = newThreshold;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SyncFromCalculatedThreshold(int threshold)
    {
        if (_isSyncing || _lastHistogram == null || _lastTotalPixels == 0)
            return;

        _isSyncing = true;
        try
        {
            if (_manualThreshold != threshold)
                _manualThreshold = threshold;

            double newPercent = CalculatePercentFromThreshold(_lastHistogram, _lastTotalPixels, threshold);
            if (Math.Abs(_percentBlack - newPercent) > 0.0001)
                _percentBlack = newPercent;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        PixelData[] pixels = buffer.Pixels;
        int length = buffer.Width * buffer.Height;

        if (SelectedMethod == BinarizationMethod.Manual)
        {
            int manual = ManualThreshold;
            CalculatedThreshold = manual;
            PixelOperations.ForEachSlice(pixels, length, manual, static (slice, state) =>
                PixelOperations.ApplyBinaryThreshold(slice, state));
            return;
        }

        _lastHistogram ??= new int[256];
        Array.Clear(_lastHistogram);
        CalculateHistogram(pixels, length, _lastHistogram, _histogramSyncLock);
        _lastTotalPixels = length;

        int threshold = SelectedMethod switch
        {
            BinarizationMethod.PercentBlack => CalculateThresholdFromPercent(_lastHistogram, _lastTotalPixels, PercentBlack),
            BinarizationMethod.MeanIterative => CalculateThresholdMeanIterative(_lastHistogram),
            BinarizationMethod.Otsu => CalculateThresholdOtsu(_lastHistogram, _lastTotalPixels),
            _ => ManualThreshold
        };

        CalculatedThreshold = threshold;
        SyncFromCalculatedThreshold(threshold);

        PixelOperations.ForEachSlice(pixels, length, threshold, static (slice, state) =>
            PixelOperations.ApplyBinaryThreshold(slice, state));
    }

    [SkipLocalsInit]
#if NET9_0_OR_GREATER
    private static void CalculateHistogram(PixelData[] pixels, int length, int[] histogram, Lock syncLock)
#else
    private static void CalculateHistogram(PixelData[] pixels, int length, int[] histogram, object syncLock)
#endif
    {
        if (length <= 0)
            return;

        if (length < PixelOperations.ParallelPixelThreshold || Environment.ProcessorCount <= 1)
        {
            PixelOperations.AccumulateHistogram(pixels.AsSpan(0, length), histogram);
            return;
        }

        int partitions = Math.Min(Environment.ProcessorCount, length / (PixelOperations.ParallelPixelThreshold / 2));
        if (partitions <= 1)
        {
            PixelOperations.AccumulateHistogram(pixels.AsSpan(0, length), histogram);
            return;
        }

        int chunkSize = (length + partitions - 1) / partitions;
        int chunkCount = (length + chunkSize - 1) / chunkSize;

        Parallel.For(0, chunkCount, chunkIndex =>
        {
            int start = chunkIndex * chunkSize;
            int count = Math.Min(chunkSize, length - start);
            Span<int> localHist = stackalloc int[256];
            localHist.Clear();

            PixelOperations.AccumulateHistogram(pixels.AsSpan(start, count), localHist);

            lock (syncLock)
            {
                for (int i = 0; i < 256; i++)
                    histogram[i] += localHist[i];
            }
        });
    }

    private static int CalculateThresholdFromPercent(int[] histogram, int totalPixels, double percent)
    {
        if (totalPixels == 0)
            return 128;

        long target = (long)(totalPixels * percent);
        long count = 0;

        for (int i = 0; i < 256; i++)
        {
            count += histogram[i];
            if (count >= target)
                return i;
        }

        return 255;
    }

    private static double CalculatePercentFromThreshold(int[] histogram, int totalPixels, int threshold)
    {
        if (totalPixels == 0)
            return 0.5;

        long count = 0;
        int limit = Math.Clamp(threshold, 0, 255);

        for (int i = 0; i <= limit; i++)
            count += histogram[i];

        return (double)count / totalPixels;
    }

    private static int CalculateThresholdMeanIterative(int[] histogram)
    {
        long sumTotal = 0;
        long totalCount = 0;

        for (int i = 0; i < 256; i++)
        {
            sumTotal += (long)i * histogram[i];
            totalCount += histogram[i];
        }

        if (totalCount == 0)
            return 128;

        int currentT = (int)(sumTotal / totalCount);
        int iterations = 0;

        do
        {
            long sumBackground = 0;
            long countBackground = 0;

            for (int i = 0; i <= currentT; i++)
            {
                sumBackground += (long)i * histogram[i];
                countBackground += histogram[i];
            }

            long sumForeground = sumTotal - sumBackground;
            long countForeground = totalCount - countBackground;

            double meanBackground = countBackground == 0 ? 0 : (double)sumBackground / countBackground;
            double meanForeground = countForeground == 0 ? 255 : (double)sumForeground / countForeground;

            int newT = (int)Math.Round((meanBackground + meanForeground) / 2.0);

            if (newT == currentT)
                break;

            currentT = newT;
            iterations++;
        } while (iterations < 100);

        return currentT;
    }

    private static int CalculateThresholdOtsu(int[] histogram, int totalPixels)
    {
        if (totalPixels == 0)
            return 128;

        long sumTotal = 0;
        for (int i = 0; i < 256; i++)
            sumTotal += (long)i * histogram[i];

        long sumBackground = 0;
        long weightBackground = 0;
        double maxVariance = 0;
        int optimalThreshold = 0;

        for (int t = 0; t < 256; t++)
        {
            weightBackground += histogram[t];
            if (weightBackground == 0)
                continue;

            long weightForeground = totalPixels - weightBackground;
            if (weightForeground == 0)
                break;

            sumBackground += (long)t * histogram[t];

            double meanBackground = (double)sumBackground / weightBackground;
            double meanForeground = (double)(sumTotal - sumBackground) / weightForeground;

            double diff = meanBackground - meanForeground;
            double betweenVariance = weightBackground * weightForeground * diff * diff;

            if (betweenVariance > maxVariance)
            {
                maxVariance = betweenVariance;
                optimalThreshold = t;
            }
        }

        return optimalThreshold;
    }
}
