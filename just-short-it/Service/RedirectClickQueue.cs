using System.Threading.Channels;

namespace JustShortIt.Service;

public sealed class RedirectClickQueue
{
    private readonly Channel<QueuedRedirectClick> _channel = Channel.CreateBounded<QueuedRedirectClick>(
        new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });

    internal ChannelReader<QueuedRedirectClick> Reader => _channel.Reader;

    public ValueTask EnqueueAsync(string redirectId, Guid redirectVersion, string? referrer, long clickedAtUtc,
        CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(new QueuedRedirectClick(redirectId, redirectVersion, referrer, clickedAtUtc), cancellationToken);

    internal void Complete() => _channel.Writer.TryComplete();
}

internal sealed record QueuedRedirectClick(string RedirectId, Guid RedirectVersion, string? Referrer, long ClickedAtUtc);
