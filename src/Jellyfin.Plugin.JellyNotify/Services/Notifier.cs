using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Turns request events into notifications for Jellyfin users.</summary>
public sealed class Notifier
{
    // These show the web interface and therefore get the popup already.
    private static readonly HashSet<string> WebClients = new(StringComparer.OrdinalIgnoreCase)
    {
        "Jellyfin Web", "Jellyfin Android", "Jellyfin iOS", "Jellyfin Media Player", "Jellyfin Desktop",
    };

    private readonly Store _store;
    private readonly UserDirectory _users;
    private readonly MediaFinder _media;
    private readonly ISessionManager _sessions;
    private readonly IServerConfigurationManager _server;
    private readonly LiveUpdates _live;
    private readonly ILogger<Notifier> _logger;
    private readonly object _ingestLock = new();
    private readonly Dictionary<string, DateTime> _unmatched = new(StringComparer.OrdinalIgnoreCase);

    public Notifier(Store store, UserDirectory users, MediaFinder media, ISessionManager sessions, IServerConfigurationManager server, LiveUpdates live, ILogger<Notifier> logger)
    {
        _store = store;
        _users = users;
        _media = media;
        _sessions = sessions;
        _server = server;
        _live = live;
        _logger = logger;
    }

    /// <summary>Requesters that match no Jellyfin user, for the settings page.</summary>
    public IReadOnlyList<string> Unmatched
    {
        get
        {
            List<string> names;
            lock (_unmatched)
            {
                names = _unmatched.OrderByDescending(p => p.Value).Select(p => p.Key).ToList();
            }

            // The administrator may have added a user or a mapping since.
            var mapping = Plugin.Instance!.Configuration.UserMapping;
            return names.Where(name => _users.Resolve(name, [name], mapping) is null).Take(20).ToList();
        }
    }

    /// <returns>queued, waiting, duplicate or unknown-user.</returns>
    public string Ingest(RequestEvent request)
    {
        var config = Plugin.Instance!.Configuration;
        if (request.Kind == Kinds.Declined && !config.NotifyDeclined)
        {
            // Handled, so that turning the setting on later does not bring up old requests.
            var history = History(request);
            if (_store.Read(s => !s.Knows(history)))
            {
                _store.Write(s => s.Remember(history));
            }

            return "disabled";
        }

        var userId = _users.Resolve(request.JellyfinUserId, request.UserNames, config.UserMapping);
        if (userId is null)
        {
            var name = request.UserNames.FirstOrDefault() ?? request.JellyfinUserId ?? "(no requester)";
            bool known;
            lock (_unmatched)
            {
                known = _unmatched.ContainsKey(name);
                _unmatched[name] = DateTime.UtcNow;
            }

            // Polling meets the same request again and again; the log needs to hear of it once.
            if (!known)
            {
                _logger.LogInformation("JellyNotify: no Jellyfin user for requester of {Title}", request.Title);
            }

            return "unknown-user";
        }

        lock (_ingestLock)
        {
            var key = $"{userId:N}|{request.Key}|{request.Kind}";
            var mediaKey = MediaKey(request);
            if (_store.Read(s => s.Knows(key) || s.Knows(History(request))))
            {
                return "duplicate";
            }

            // Two sources may report the same title, for example a webhook and polling.
            var duplicate = _store.Read(s => s.Notifications.Any(n => n.UserId == userId && n.MediaKey == mediaKey && n.Kind == request.Kind && n.Created > DateTime.UtcNow.AddHours(-24))
                || s.Pending.Any(p => p.UserId == userId && MediaKey(p.Event) == mediaKey && p.Event.Kind == request.Kind));
            if (duplicate)
            {
                _store.Write(s => s.Remember(key));
                return "duplicate";
            }

            var (item, exists) = Find(userId.Value, request);
            if (!exists && request.Kind == Kinds.Available && config.WaitForLibraryMinutes > 0)
            {
                _store.Write(s =>
                {
                    s.Remember(key);
                    s.Pending.Add(new PendingEvent { UserId = userId.Value, Event = request, Deadline = DateTime.UtcNow.AddMinutes(config.WaitForLibraryMinutes) });
                });
                return "waiting";
            }

            _store.Write(s => s.Remember(key));
            Deliver(userId.Value, request, item);
            return "queued";
        }
    }

    /// <summary>
    /// Marks requests as handled without telling anyone (history of a newly connected source). This holds for
    /// every user, so adding a user mapping later does not bring up old requests.
    /// </summary>
    public void Skip(IReadOnlyList<RequestEvent> requests, string baseline)
        => _store.Write(s =>
        {
            foreach (var request in requests)
            {
                s.Remember(History(request));
            }

            s.Baselines.Add(baseline);
        });

    public void ProcessPending()
    {
        foreach (var pending in _store.Read(s => s.Pending.ToList()))
        {
            var (item, exists) = Find(pending.UserId, pending.Event);
            if (!exists && pending.Deadline > DateTime.UtcNow)
            {
                continue;
            }

            lock (_ingestLock)
            {
                if (_store.Write(s => s.Pending.Remove(pending)))
                {
                    Deliver(pending.UserId, pending.Event, item);
                }
            }
        }
    }

    public void ProcessWishes()
    {
        foreach (var wish in _store.Read(s => s.Wishes.Where(w => w.Status == "open").ToList()))
        {
            var item = _media.Find(wish.UserId, null, wish.MediaType, wish.Title, wish.Year, null, null, null);
            if (item is not null)
            {
                CloseWish(wish.Id, "fulfilled", item);
            }
        }
    }

    public bool CloseWish(string id, string status, Guid? item = null)
    {
        var wish = _store.Write(s =>
        {
            var found = s.Wishes.FirstOrDefault(w => w.Id == id && w.Status == "open");
            if (found is not null)
            {
                found.Status = status;
                found.Closed = DateTime.UtcNow;
            }

            return found;
        });
        if (wish is null)
        {
            return false;
        }

        var request = new RequestEvent
        {
            Source = "wishlist",
            Key = "wish:" + wish.Id,
            Kind = status == "fulfilled" ? Kinds.Available : Kinds.Declined,
            Title = wish.Title,
            MediaType = wish.MediaType,
            Year = wish.Year,
        };
        Deliver(wish.UserId, request, item ?? (status == "fulfilled" ? Find(wish.UserId, request).Item : null));
        return true;
    }

    public void DeleteWish(string id)
    {
        var wish = _store.Write(s =>
        {
            var found = s.Wishes.FirstOrDefault(w => w.Id == id);
            if (found is not null)
            {
                s.Wishes.Remove(found);
            }

            return found;
        });
        if (wish is not null)
        {
            _live.Touch(wish.UserId);
        }
    }

    public void Broadcast(IEnumerable<Guid> userIds, string title, string message)
    {
        foreach (var userId in userIds)
        {
            Add(new Notification { UserId = userId, Kind = Kinds.Message, Title = title, Text = message, Source = "admin" });
        }
    }

    private static string History(RequestEvent request) => $"*|{request.Key}|{request.Kind}";

    private static string MediaKey(RequestEvent request)
    {
        var id = request.Tmdb ?? request.Imdb ?? request.Tvdb ?? Text.Normalize(request.Title);
        return request.MediaType + ":" + (string.IsNullOrEmpty(id) ? request.Key : id);
    }

    /// <summary>The item to link to, and whether the library has the title at all: maybe this user may not see it.</summary>
    private (Guid? Item, bool Exists) Find(Guid userId, RequestEvent request)
    {
        Guid? For(Guid? viewer) => _media.Find(viewer, request.JellyfinItemId, request.MediaType, request.Title, request.Year, request.Tmdb, request.Tvdb, request.Imdb);
        var item = For(userId);
        return (item, item is not null || For(null) is not null);
    }

    private void Deliver(Guid userId, RequestEvent request, Guid? item)
    {
        var text = string.IsNullOrWhiteSpace(request.Text) ? Wording.Standard(request.MediaType, request.Kind, item is not null) : request.Text;
        var title = string.IsNullOrWhiteSpace(request.Title) && item is { } id ? _media.Name(id) : request.Title;
        Add(new Notification
        {
            UserId = userId,
            Kind = request.Kind,
            Title = string.IsNullOrWhiteSpace(title) ? "Your request" : Text.Limit(title, 200),
            Text = Text.Limit(text, 1000),
            MediaType = request.MediaType,
            ItemId = item,
            Source = request.Source,
            MediaKey = MediaKey(request),
        });
    }

    private void Add(Notification notification)
    {
        _store.Write(s => s.Notifications.Add(notification));
        _live.Touch(notification.UserId);
        if (Plugin.Instance!.Configuration.NativeMessages)
        {
            _ = SendToAppsAsync(notification);
        }
    }

    /// <summary>TV and native apps do not run the web script; they get Jellyfin's own message command.</summary>
    private async Task SendToAppsAsync(Notification notification)
    {
        var sessions = _sessions.Sessions.Where(s => s.UserId == notification.UserId
            && s.SupportedCommands.Contains(GeneralCommandType.DisplayMessage)
            && !WebClients.Contains(s.Client)).ToList();
        foreach (var session in sessions)
        {
            try
            {
                var (header, text) = Wording.ForApps(notification, _server.Configuration.UICulture);
                var command = new MessageCommand { Header = header, Text = text, TimeoutMs = 10000 };
                await _sessions.SendMessageCommand(null, session.Id, command, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "JellyNotify: could not message a session");
            }
        }
    }
}
