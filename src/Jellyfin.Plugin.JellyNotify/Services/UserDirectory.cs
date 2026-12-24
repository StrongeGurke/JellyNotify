using System.Collections;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.JellyNotify.Services;

public sealed record KnownUser(Guid Id, string Name);

/// <summary>Finds the Jellyfin user behind a requester of an external app.</summary>
public sealed class UserDirectory
{
    private readonly IUserManager _users;

    public UserDirectory(IUserManager users)
    {
        _users = users;
    }

    public IReadOnlyList<KnownUser> All()
    {
        // Jellyfin releases differ: some have a Users property, others a GetUsers method.
        var type = typeof(IUserManager);
        var list = type.GetMethod("GetUsers", Type.EmptyTypes) is { } method
            ? method.Invoke(_users, null)
            : type.GetProperty("Users")!.GetValue(_users);
        return ((IEnumerable)list!).Cast<object>()
            .Select(u => new KnownUser(
                (Guid)u.GetType().GetProperty("Id")!.GetValue(u)!,
                (string)u.GetType().GetProperty("Username")!.GetValue(u)!))
            .ToList();
    }

    public Guid? Resolve(string? jellyfinId, IReadOnlyList<string> names, string mapping)
        => Match(All(), jellyfinId, names, mapping);

    internal static Guid? Match(IReadOnlyList<KnownUser> users, string? jellyfinId, IReadOnlyList<string> names, string mapping)
    {
        if (Guid.TryParse(jellyfinId, out var id) && users.Any(u => u.Id == id))
        {
            return id;
        }

        var map = ParseMapping(mapping);
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var wanted = map.TryGetValue(name.Trim(), out var mapped) ? mapped : name.Trim();
            var user = users.FirstOrDefault(u => string.Equals(u.Name, wanted, StringComparison.OrdinalIgnoreCase));
            if (user is not null)
            {
                return user.Id;
            }
        }

        return null;
    }

    internal static Dictionary<string, string> ParseMapping(string mapping)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (mapping ?? string.Empty).Split('\n'))
        {
            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
            {
                map[parts[0]] = parts[1];
            }
        }

        return map;
    }
}
