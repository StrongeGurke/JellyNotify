using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Looks up a requested title in the Jellyfin library.</summary>
public sealed class MediaFinder
{
    private readonly ILibraryManager _library;

    public MediaFinder(ILibraryManager library)
    {
        _library = library;
    }

    public Guid? Find(string? itemId, string mediaType, string title, int? year, string? tmdb, string? tvdb, string? imdb)
    {
        if (Guid.TryParse(itemId, out var id) && _library.GetItemById(id) is not null)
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
            var match = Query(kinds, q => SetProvider(q, provider, value))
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

        return Query(kinds, q => q.SearchTerm = title)
            .FirstOrDefault(i => (Text.Normalize(i.Name) == wanted || Text.Normalize(i.OriginalTitle) == wanted)
                && (year is null || i.ProductionYear is null || Math.Abs(i.ProductionYear.Value - year.Value) <= 1))
            ?.Id;
    }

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

    private IReadOnlyList<BaseItem> Query(BaseItemKind[] kinds, Action<InternalItemsQuery> filter)
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = kinds,
            Recursive = true,
            IsVirtualItem = false,
            Limit = 50,
        };
        filter(query);
        return _library.GetItemList(query);
    }
}
