using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Looks up a requested title in the Jellyfin library.</summary>
public sealed class MediaFinder
{
    private readonly ILibraryManager _library;
    private readonly IUserManager _users;

    public MediaFinder(ILibraryManager library, IUserManager users)
    {
        _library = library;
        _users = users;
    }

    /// <param name="viewer">Only what this user may see. Null looks at the whole library.</param>
    public Guid? Find(Guid? viewer, string? itemId, string mediaType, string title, int? year, string? tmdb, string? tvdb, string? imdb)
    {
        var user = viewer is { } viewerId ? _users.GetUserById(viewerId) : null;
        if (viewer is not null && user is null)
        {
            return null;
        }

        if (Guid.TryParse(itemId, out var id) && _library.GetItemById<BaseItem>(id, user) is not null)
        {
            return id;
        }

        var kinds = Kinds(mediaType);
        var ids = new Dictionary<string, string>();
        Add(ids, MetadataProvider.Tmdb, tmdb);
        Add(ids, MetadataProvider.Tvdb, tvdb);
        Add(ids, MetadataProvider.Imdb, imdb);

        // Provider ids are checked one at a time: a TMDb id of a film must not match a series.
        foreach (var (provider, value) in ids)
        {
            var match = Query(user, kinds, q => SetProvider(q, provider, value))
                .FirstOrDefault(i => string.Equals(i.ProviderIds.GetValueOrDefault(provider), value, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.Id;
            }
        }

        var wanted = Text.Normalize(title);
        if (wanted.Length == 0)
        {
            return null;
        }

        return Query(user, kinds, q => q.SearchTerm = title)
            .FirstOrDefault(i => (Text.Normalize(i.Name) == wanted || Text.Normalize(i.OriginalTitle) == wanted)
                && !IsAnother(i, ids)
                && (year is null || i.ProductionYear is null || Math.Abs(i.ProductionYear.Value - year.Value) <= 1))
            ?.Id;
    }

    public string? Name(Guid item) => _library.GetItemById(item)?.Name;

    /// <summary>Same name, but the databases know it as a different title, for example a remake.</summary>
    private static bool IsAnother(BaseItem item, Dictionary<string, string> ids)
        => ids.Any(p => item.ProviderIds.GetValueOrDefault(p.Key) is { Length: > 0 } id && !string.Equals(id, p.Value, StringComparison.OrdinalIgnoreCase));

    private static void Add(Dictionary<string, string> ids, MetadataProvider provider, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && value != "0")
        {
            ids[provider.ToString()] = value;
        }
    }

    private static void SetProvider(InternalItemsQuery query, string provider, string value)
        => query.HasAnyProviderId = new Dictionary<string, string> { [provider] = value };

    private static BaseItemKind[] Kinds(string mediaType) => mediaType switch
    {
        "movie" => [BaseItemKind.Movie],
        "series" => [BaseItemKind.Series],
        "music" => [BaseItemKind.MusicAlbum, BaseItemKind.MusicArtist],
        "book" => [BaseItemKind.Book, BaseItemKind.AudioBook],
        _ => [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.MusicAlbum, BaseItemKind.Book, BaseItemKind.AudioBook],
    };

    private IReadOnlyList<BaseItem> Query(User? user, BaseItemKind[] kinds, Action<InternalItemsQuery> filter)
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = kinds,
            Recursive = true,
            IsVirtualItem = false,
            Limit = 50,
        };
        if (user is not null)
        {
            query.SetUser(user);
        }

        filter(query);
        return _library.GetItemList(query);
    }
}
