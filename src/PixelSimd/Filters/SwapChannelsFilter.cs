namespace PixelSimd.Filters;

/// <summary>
/// Swaps a pair of RGB color channels in place while preserving alpha.
/// </summary>
public sealed class SwapChannelsFilter : IFilter
{
    /// <summary>
    /// Gets or sets the channel pair to swap. Defaults to <see cref="SwapMode.RB"/>.
    /// </summary>
    public SwapMode SelectedMode { get; set; } = SwapMode.RB;

    /// <summary>
    /// Initializes a new <see cref="SwapChannelsFilter"/> swapping the red and blue channels.
    /// </summary>
    public SwapChannelsFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="SwapChannelsFilter"/> with the specified swap mode.
    /// </summary>
    /// <param name="selectedMode">The channel pair to swap.</param>
    public SwapChannelsFilter(SwapMode selectedMode)
    {
        SelectedMode = selectedMode;
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        uint pattern = PixelOperations.GetSwapPattern(SelectedMode);
        if (pattern == 0u)
            return;

        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, pattern, static (slice, state) =>
            PixelOperations.ShuffleChannels(slice, state));
    }
}
