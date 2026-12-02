using System.Threading.Channels;

namespace EaTool.Api.Services.Email;

public sealed class EmailOutboxSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    public void Notify()
    {
        _channel.Writer.TryWrite(true);
    }

    public async ValueTask WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await _channel.Reader.WaitToReadAsync(timeoutCts.Token);
            while (_channel.Reader.TryRead(out _))
            {
                // Drain coalesced notifications
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Poll timeout elapsed
        }
    }
}
