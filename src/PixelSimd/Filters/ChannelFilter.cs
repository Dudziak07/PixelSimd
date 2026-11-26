namespace PixelSimd.Filters;

/// <summary>
/// Isolates a single RGB color channel in place while preserving alpha.
/// </summary>
public sealed class ChannelFilter : IFilter
{
    /// <summary>
    /// Gets or sets the RGB channel to isolate. Defaults to <see cref="ChannelSelector.R"/>.
    /// </summary>
    public ChannelSelector SelectedChannel { get; set; } = ChannelSelector.R;

    /// <summary>
    /// Initializes a new <see cref="ChannelFilter"/> isolating the red channel.
    /// </summary>
    public ChannelFilter()
    {
    }

    /// <summary>
    /// Initializes a new <see cref="ChannelFilter"/> with the specified channel selection.
    /// </summary>
    /// <param name="selectedChannel">The RGB channel to isolate.</param>
    public ChannelFilter(ChannelSelector selectedChannel)
    {
        SelectedChannel = selectedChannel;
    }

    /// <inheritdoc />
    public void Apply(ImageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        uint mask = PixelOperations.GetChannelMask(SelectedChannel);
        if (mask == 0u)
            return;

        PixelOperations.ForEachSlice(buffer.Pixels, buffer.Width * buffer.Height, mask, static (slice, state) =>
            PixelOperations.ApplyAndMask(slice, state));
    }
}
