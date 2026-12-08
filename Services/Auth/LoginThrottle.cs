using System.Collections.Concurrent;
using Erms.Infrastructure;
using Microsoft.Extensions.Options;

namespace Erms.Services.Auth;

public readonly record struct ThrottleDecision(bool Allowed, int RetryAfterSeconds);

/// <summary>
/// Sliding-window counter of failed logins per client IP. With the defaults (5 failures / 60 s)
/// the 6th attempt inside the window is refused with HTTP 429 before credentials are checked.
/// A successful login clears the counter. In-memory: one instance per app process.
/// </summary>
public interface ILoginThrottle
{
    ThrottleDecision Check(string clientKey);
    void RegisterFailure(string clientKey);
    void Reset(string clientKey);
}

public sealed class LoginThrottle : ILoginThrottle
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _failures = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private DateTimeOffset _lastSweep;

    public LoginThrottle(TimeProvider time, IOptions<SecurityOptions> options)
    {
        _time = time;
        _maxFailures = Math.Max(1, options.Value.LoginThrottle.MaxFailedAttempts);
        _window = TimeSpan.FromSeconds(Math.Max(1, options.Value.LoginThrottle.WindowSeconds));
        _lastSweep = time.GetUtcNow();
    }

    public ThrottleDecision Check(string clientKey)
    {
        if (!_failures.TryGetValue(clientKey, out var queue))
        {
            return new ThrottleDecision(true, 0);
        }

        var now = _time.GetUtcNow();
        lock (queue)
        {
            Prune(queue, now);
            if (queue.Count < _maxFailures)
            {
                return new ThrottleDecision(true, 0);
            }

            var retryAfter = queue.Peek() + _window - now;
            return new ThrottleDecision(false, Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)));
        }
    }

    public void RegisterFailure(string clientKey)
    {
        var now = _time.GetUtcNow();
        var queue = _failures.GetOrAdd(clientKey, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            Prune(queue, now);
            queue.Enqueue(now);
        }

        SweepIfDue(now);
    }

    public void Reset(string clientKey) => _failures.TryRemove(clientKey, out _);

    private void Prune(Queue<DateTimeOffset> queue, DateTimeOffset now)
    {
        while (queue.Count > 0 && now - queue.Peek() >= _window)
        {
            queue.Dequeue();
        }
    }

    private void SweepIfDue(DateTimeOffset now)
    {
        if (now - _lastSweep < SweepInterval)
        {
            return;
        }

        _lastSweep = now;
        foreach (var (key, queue) in _failures)
        {
            lock (queue)
            {
                Prune(queue, now);
                if (queue.Count == 0)
                {
                    _failures.TryRemove(key, out _);
                }
            }
        }
    }
}
