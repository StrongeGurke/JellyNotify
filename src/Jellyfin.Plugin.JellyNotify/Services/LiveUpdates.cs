using System.Collections.Concurrent;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Lets an open web page wait until something changes for its user, instead of asking again and again.</summary>
public sealed class LiveUpdates
{
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

    /// <summary>Different after every start, so that pages opened before a restart notice it.</summary>
    private readonly long _first = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public long Revision(Guid userId) => Get(userId).Revision;

    /// <summary>Something changed for this user.</summary>
    public void Touch(Guid userId)
    {
        while (true)
        {
            var old = Get(userId);
            if (_entries.TryUpdate(userId, new Entry(old.Revision + 1), old))
            {
                old.Changed.TrySetResult();
                return;
            }
        }
    }

    /// <summary>Returns the current revision as soon as it differs from the known one, or when the time is up.</summary>
    public async Task<long> WaitAsync(Guid userId, long known, TimeSpan patience, CancellationToken cancellationToken)
    {
        var entry = Get(userId);
        if (entry.Revision == known)
        {
            try
            {
                await entry.Changed.Task.WaitAsync(patience, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
        }

        return Revision(userId);
    }

    private Entry Get(Guid userId) => _entries.GetOrAdd(userId, _ => new Entry(_first));

    private sealed record Entry(long Revision)
    {
        public TaskCompletionSource Changed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
