using FluentAria.App.Contracts;

namespace FluentAria.App.Services;

public sealed class ActivationQueueService : IActivationQueueService
{
    private readonly object _gate = new();
    private readonly Queue<string> _pending = new();
    private bool _initialized;

    public event EventHandler<IReadOnlyList<string>>? ActivationPayloadReceived;

    public void EnqueuePayloads(IEnumerable<string> payloads)
    {
        var accepted = payloads.Select(value => value.Trim().Trim('"'))
            .Where(IsSupportedPayload).ToArray();
        if (accepted.Length == 0) return;
        EventHandler<IReadOnlyList<string>>? handler;
        lock (_gate)
        {
            foreach (var payload in accepted) _pending.Enqueue(payload);
            handler = _initialized ? ActivationPayloadReceived : null;
        }
        // The event is a wake-up; DrainPending remains the single consumption boundary.
        handler?.Invoke(this, accepted);
    }

    public IReadOnlyList<string> DrainPending()
    {
        lock (_gate)
        {
            _initialized = true;
            var result = _pending.ToArray();
            _pending.Clear();
            return result;
        }
    }

    internal static bool IsSupportedPayload(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("ed2k:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return true;
        return Path.GetExtension(value).Equals(".torrent", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(value).Equals(".metalink", StringComparison.OrdinalIgnoreCase);
    }
}
