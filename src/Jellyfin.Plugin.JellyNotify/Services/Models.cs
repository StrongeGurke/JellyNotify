using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.JellyNotify.Services;

public static class Kinds
{
    public const string Available = "available";
    public const string Declined = "declined";
    public const string Message = "message";
}

/// <summary>Something a request system reports about one request.</summary>
public sealed record RequestEvent
{
    public required string Source { get; init; }

    /// <summary>Stable key of the request inside its source; the same request is only announced once.</summary>
    public required string Key { get; init; }

    public string Kind { get; init; } = Kinds.Available;

    public string Title { get; init; } = string.Empty;

    /// <summary>movie, series, music, book or other.</summary>
    public string MediaType { get; init; } = "other";

    public int? Year { get; init; }

    public string? Tmdb { get; init; }

    public string? Tvdb { get; init; }

    public string? Imdb { get; init; }

    public string? JellyfinUserId { get; init; }

    public string? JellyfinItemId { get; init; }

    /// <summary>Names of the requester, best first.</summary>
    public IReadOnlyList<string> UserNames { get; init; } = [];

    public string? Text { get; init; }

    /// <summary>Set while it is open whether one of these requested seasons is there.</summary>
    [JsonIgnore]
    public IReadOnlyList<int>? SeasonsToCheck { get; init; }

    [JsonIgnore]
    public bool Is4K { get; init; }
}

public sealed class Notification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public Guid UserId { get; set; }

    public string Kind { get; set; } = Kinds.Available;

    public string Title { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public string MediaType { get; set; } = "other";

    public Guid? ItemId { get; set; }

    public string Source { get; set; } = string.Empty;

    public string MediaKey { get; set; } = string.Empty;

    public DateTime Created { get; set; } = DateTime.UtcNow;

    public bool Read { get; set; }
}

public sealed class PendingEvent
{
    public Guid UserId { get; set; }

    public RequestEvent Event { get; set; } = null!;

    public DateTime Deadline { get; set; }
}

public sealed class Wish
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public Guid UserId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string MediaType { get; set; } = "movie";

    public int? Year { get; set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>open, fulfilled or declined.</summary>
    public string Status { get; set; } = "open";

    public DateTime Created { get; set; } = DateTime.UtcNow;

    public DateTime? Closed { get; set; }
}

public sealed class Preferences
{
    public string? Theme { get; set; }

    public string? Layout { get; set; }

    public string? Accent { get; set; }

    public bool Popups { get; set; } = true;
}

public sealed class State
{
    public List<Notification> Notifications { get; set; } = [];

    public List<PendingEvent> Pending { get; set; } = [];

    public List<Wish> Wishes { get; set; } = [];

    /// <summary>Request keys already handled, oldest first.</summary>
    public List<string> Seen { get; set; } = [];

    private HashSet<string>? _known;

    public bool Knows(string key) => Known().Contains(key);

    public void Remember(string key)
    {
        if (Known().Add(key))
        {
            Seen.Add(key);
        }
    }

    /// <summary>Forgets the oldest keys beyond the limit.</summary>
    public void TrimSeen(int limit)
    {
        if (Seen.Count > limit)
        {
            Seen.RemoveRange(0, Seen.Count - limit);
            _known = null;
        }
    }

    private HashSet<string> Known() => _known ??= Seen.ToHashSet();

    /// <summary>Sources whose history has been recorded without notifying.</summary>
    public List<string> Baselines { get; set; } = [];

    public Dictionary<string, Preferences> Preferences { get; set; } = [];
}
