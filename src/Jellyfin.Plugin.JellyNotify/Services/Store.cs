using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>The plugin's small database: one JSON file, replaced atomically.</summary>
public sealed class Store
{
    private const int MaxSeen = 20000;
    private const int MaxPerUser = 100;

    private readonly object _lock = new();
    private readonly string _path;
    private State _state = new();

    public Store(IApplicationPaths paths, ILogger<Store> logger)
        : this(Path.Combine(paths.DataPath, "jellynotify", "state.json"), logger)
    {
    }

    internal Store(string path, ILogger? logger = null)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            _state = JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new State();
        }
        catch (JsonException ex)
        {
            // Keep the broken file for the administrator instead of overwriting it.
            File.Move(path, path + ".broken-" + DateTime.UtcNow.Ticks, true);
            logger?.LogError(ex, "JellyNotify state was unreadable and has been set aside");
        }
    }

    public T Read<T>(Func<State, T> read)
    {
        lock (_lock)
        {
            return read(_state);
        }
    }

    public T Write<T>(Func<State, T> write)
    {
        lock (_lock)
        {
            var result = write(_state);
            Trim();
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_state));
            File.Move(temporary, _path, true);
            return result;
        }
    }

    public void Write(Action<State> write) => Write(state =>
    {
        write(state);
        return true;
    });

    private void Trim()
    {
        if (_state.Seen.Count > MaxSeen)
        {
            _state.Seen.RemoveRange(0, _state.Seen.Count - MaxSeen);
        }

        foreach (var group in _state.Notifications.GroupBy(n => n.UserId).Where(g => g.Count() > MaxPerUser).ToList())
        {
            var drop = group.OrderByDescending(n => n.Created).Skip(MaxPerUser).ToHashSet();
            _state.Notifications.RemoveAll(drop.Contains);
        }
    }
}
