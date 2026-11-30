using System.Net;

namespace JustShortIt.Service;

public sealed class LoginRateLimiter(TimeProvider clock)
{
    private const int AttemptsPerWindow = 5;
    private const int MaxTrackedAddresses = 4096;
    private static readonly TimeSpan WindowDuration = TimeSpan.FromMinutes(1);

    private readonly Lock _sync = new();
    private readonly Dictionary<string, AttemptWindow> _attempts = new();
    // Windows all have the same duration, so the oldest address expires first.
    private readonly Queue<string> _addresses = new();

    public TimeSpan? ConsumeAttempt(IPAddress? address)
    {
        if (address is { IsIPv4MappedToIPv6: true })
        {
            address = address.MapToIPv4();
        }

        var key = address?.ToString() ?? "unknown";
        lock (_sync)
        {
            var now = clock.GetTimestamp();
            while (_addresses.TryPeek(out var oldest) && RemainingTime(_attempts[oldest], now) <= TimeSpan.Zero)
            {
                _attempts.Remove(_addresses.Dequeue());
            }

            if (!_attempts.TryGetValue(key, out var window))
            {
                if (_attempts.Count == MaxTrackedAddresses)
                {
                    return RemainingTime(_attempts[_addresses.Peek()], now);
                }

                window = new AttemptWindow(now);
                _attempts.Add(key, window);
                _addresses.Enqueue(key);
            }

            if (window.Attempts >= AttemptsPerWindow)
            {
                return RemainingTime(window, now);
            }

            window.Attempts++;
            return null;
        }
    }

    private TimeSpan RemainingTime(AttemptWindow window, long now) =>
        WindowDuration - clock.GetElapsedTime(window.StartedAt, now);

    private sealed class AttemptWindow(long startedAt)
    {
        public long StartedAt { get; } = startedAt;
        public int Attempts { get; set; }
    }
}
