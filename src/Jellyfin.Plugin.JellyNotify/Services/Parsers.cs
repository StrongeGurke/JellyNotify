using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.JellyNotify.Services;

/// <summary>Reads the webhook payloads and API answers of the supported request systems.</summary>
public static partial class Parsers
{
    private const int Declined = 3;
    private const int Completed = 5;
    private const int PartiallyAvailable = 4;
    private const int Available = 5;

    /// <summary>Seerr, Overseerr and Jellyseerr webhook, default or customised template.</summary>
    public static IReadOnlyList<RequestEvent> SeerrWebhook(JsonElement body, bool partial)
    {
        var type = Str(body, "notification_type");
        var kind = type == "MEDIA_AVAILABLE" ? Kinds.Available : type == "MEDIA_DECLINED" ? Kinds.Declined : null;
        if (kind is null)
        {
            return [];
        }

        var media = Obj(body, "media");
        var request = Obj(body, "request");
        var requestId = Str(request, "request_id") ?? Str(body, "request_id");
        var (title, year) = Text.SplitYear(Str(body, "subject"));
        var mediaType = Type(Str(media, "media_type") ?? Str(body, "media_type"));
        if (!partial && mediaType == "series" && Str(media, "status") == "PARTIALLY_AVAILABLE")
        {
            return [];
        }

        var tmdb = Str(media, "tmdbId") ?? Str(body, "media_tmdbid");
        return
        [
            new RequestEvent
            {
                Source = "seerr",
                Key = "seerr:" + (requestId ?? mediaType + ":" + (tmdb ?? title)),
                Kind = kind,
                Title = title,
                Year = year,
                MediaType = mediaType,
                Tmdb = tmdb,
                Tvdb = Str(media, "tvdbId"),
                Imdb = Str(media, "imdbId"),
                JellyfinItemId = Str(media, "jellyfinMediaId") ?? Str(media, "media_jellyfinMediaId"),
                JellyfinUserId = Str(request, "requestedBy_jellyfinUserId") ?? Str(body, "requestedBy_jellyfinUserId"),
                UserNames = Names(Str(request, "requestedBy_username"), Str(body, "requestedBy_username")),
            },
        ];
    }

    /// <summary>One page of GET /api/v1/request. Titles are filled in later.</summary>
    public static IReadOnlyList<RequestEvent> SeerrRequests(JsonElement page, bool partial)
    {
        var events = new List<RequestEvent>();
        foreach (var request in Array(page, "results"))
        {
            var media = Obj(request, "media");
            var by = Obj(request, "requestedBy");
            var is4K = Str(request, "is4k") == "true";
            var mediaStatus = Int(media, is4K ? "status4k" : "status");
            var status = Int(request, "status");
            var mediaType = Type(Str(media, "mediaType") ?? Str(request, "type"));
            string kind;
            var key = "seerr:" + Str(request, "id");
            if (status == Declined)
            {
                kind = Kinds.Declined;
            }
            else if (status == Completed || mediaStatus == Available
                || (partial && mediaType == "series" && mediaStatus == PartiallyAvailable))
            {
                kind = Kinds.Available;
            }
            else
            {
                continue;
            }

            events.Add(new RequestEvent
            {
                Source = "seerr",
                Key = key,
                Kind = kind,
                MediaType = mediaType,
                Tmdb = Str(media, "tmdbId"),
                Tvdb = Str(media, "tvdbId"),
                Imdb = Str(media, "imdbId"),
                JellyfinItemId = Str(media, is4K ? "jellyfinMediaId4k" : "jellyfinMediaId"),
                JellyfinUserId = Str(by, "jellyfinUserId"),
                UserNames = Names(Str(by, "jellyfinUsername"), Str(by, "username"), Str(by, "plexUsername"), Str(by, "displayName")),
            });
        }

        return events;
    }

    /// <summary>Ombi webhook (flat object with camelCase template variables).</summary>
    public static IReadOnlyList<RequestEvent> OmbiWebhook(JsonElement body, bool partial)
    {
        var type = Str(body, "notificationType");
        var kind = type switch
        {
            "RequestAvailable" => Kinds.Available,
            "PartiallyAvailable" when partial => Kinds.Available,
            "RequestDeclined" => Kinds.Declined,
            _ => null,
        };
        if (kind is null)
        {
            return [];
        }

        var mediaType = Type(Str(body, "type"));
        var title = Str(body, "title") ?? string.Empty;
        var requestId = Str(body, "requestId");
        return
        [
            new RequestEvent
            {
                Source = "ombi",
                Key = $"ombi:{mediaType}:{requestId ?? title}",
                Kind = kind,
                Title = title,
                Year = Number(Str(body, "year")),
                MediaType = mediaType,
                Tmdb = Str(body, "providerId"),
                UserNames = Names(Str(body, "requestedUser"), Str(body, "userName"), Str(body, "alias")),
                Text = kind == Kinds.Declined ? Str(body, "denyReason") : null,
            },
        ];
    }

    /// <summary>GET /api/v1/Request/movie.</summary>
    public static IReadOnlyList<RequestEvent> OmbiMovies(JsonElement list)
    {
        var events = new List<RequestEvent>();
        foreach (var request in Array(list))
        {
            var kind = Str(request, "available") == "true" || Str(request, "available4K") == "true" ? Kinds.Available
                : Str(request, "denied") == "true" ? Kinds.Declined : null;
            if (kind is null)
            {
                continue;
            }

            events.Add(new RequestEvent
            {
                Source = "ombi",
                Key = "ombi:movie:" + Str(request, "id"),
                Kind = kind,
                Title = Str(request, "title") ?? string.Empty,
                MediaType = "movie",
                Tmdb = Str(request, "theMovieDbId"),
                Imdb = Str(request, "imdbId"),
                UserNames = OmbiNames(request),
                Text = kind == Kinds.Declined ? Str(request, "deniedReason") : null,
            });
        }

        return events;
    }

    /// <summary>GET /api/v1/Request/tv: every child is one user's request.</summary>
    public static IReadOnlyList<RequestEvent> OmbiShows(JsonElement list)
    {
        var events = new List<RequestEvent>();
        foreach (var show in Array(list))
        {
            foreach (var child in Array(show, "childRequests"))
            {
                var kind = Str(child, "available") == "true" ? Kinds.Available
                    : Str(child, "denied") == "true" ? Kinds.Declined : null;
                if (kind is null)
                {
                    continue;
                }

                events.Add(new RequestEvent
                {
                    Source = "ombi",
                    Key = "ombi:series:" + Str(child, "id"),
                    Kind = kind,
                    Title = Str(show, "title") ?? Str(child, "title") ?? string.Empty,
                    MediaType = "series",
                    Tmdb = Str(show, "externalProviderId"),
                    Tvdb = Str(show, "tvDbId"),
                    Imdb = Str(show, "imdbId"),
                    UserNames = OmbiNames(child),
                    Text = kind == Kinds.Declined ? Str(child, "deniedReason") : null,
                });
            }
        }

        return events;
    }

    /// <summary>Radarr and Sonarr "On Import" webhooks. The requester comes from the tags Seerr adds.</summary>
    public static IReadOnlyList<RequestEvent> ArrWebhook(JsonElement body)
    {
        if (Str(body, "eventType") != "Download" || Str(body, "isUpgrade") == "true")
        {
            return [];
        }

        var isMovie = body.TryGetProperty("movie", out var media);
        if (!isMovie && !body.TryGetProperty("series", out media))
        {
            return [];
        }

        var mediaType = isMovie ? "movie" : "series";
        var title = Str(media, "title") ?? string.Empty;
        var tmdb = Str(media, "tmdbId");
        var id = tmdb ?? Str(media, "tvdbId") ?? title;
        return Array(media, "tags")
            .Where(t => t.ValueKind == JsonValueKind.String)
            .Select(t => TagName(t.GetString()!))
            .Where(n => n.Length > 0)
            .Select(name => new RequestEvent
            {
                Source = isMovie ? "radarr" : "sonarr",
                Key = $"arr:{mediaType}:{id}:{name.ToLowerInvariant()}",
                Title = title,
                Year = Number(Str(media, "year")),
                MediaType = mediaType,
                Tmdb = tmdb,
                Tvdb = Str(media, "tvdbId"),
                Imdb = Str(media, "imdbId"),
                UserNames = [name],
            })
            .ToList();
    }

    /// <summary>The documented JellyNotify format, for scripts, bots and everything else.</summary>
    public static IReadOnlyList<RequestEvent> Generic(JsonElement body)
    {
        var title = Str(body, "title");
        var user = Str(body, "user");
        var userId = Str(body, "userId");
        if (title is null || (user is null && userId is null))
        {
            return [];
        }

        var kind = Str(body, "status") == Kinds.Declined ? Kinds.Declined : Kinds.Available;
        var mediaType = Type(Str(body, "type"));
        var tmdb = Str(body, "tmdbId");
        return
        [
            new RequestEvent
            {
                Source = "generic",
                // Without a requestId each call counts; identical ones within a day are still merged.
                Key = "generic:" + (Str(body, "requestId") ?? Guid.NewGuid().ToString("N")),
                Kind = kind,
                Title = title,
                Year = Number(Str(body, "year")),
                MediaType = mediaType,
                Tmdb = tmdb,
                Tvdb = Str(body, "tvdbId"),
                Imdb = Str(body, "imdbId"),
                JellyfinUserId = userId,
                UserNames = Names(user),
                Text = Str(body, "message"),
            },
        ];
    }

    internal static string TagName(string tag)
    {
        // Seerr tags look like "3-alice" or "3 - alice".
        var match = SeerrTag().Match(tag);
        return (match.Success ? match.Groups[1].Value : tag).Trim();
    }

    private static IReadOnlyList<string> OmbiNames(JsonElement request)
    {
        var user = Obj(request, "requestedUser");
        return Names(Str(user, "userName"), Str(user, "alias"), Str(request, "requestedByAlias"));
    }

    private static IReadOnlyList<string> Names(params string?[] names)
        => names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Type(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "movie" => "movie",
        "tv" or "series" or "tv show" or "tvshow" => "series",
        "music" or "album" or "artist" => "music",
        "book" or "audiobook" => "book",
        _ => "other",
    };

    private static int? Number(string? value)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static JsonElement Obj(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value : default;

    private static IEnumerable<JsonElement> Array(JsonElement element, string? name = null)
    {
        var value = element;
        if (name is not null && (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out value)))
        {
            return [];
        }

        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : [];
    }

    private static int Int(JsonElement element, string name) => Number(Str(element, name)) ?? 0;

    /// <summary>A scalar as text; empty strings and unresolved template variables count as missing.</summary>
    private static string? Str(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) || text.Contains("{{", StringComparison.Ordinal) ? null : text.Trim();
    }

    [GeneratedRegex(@"^\s*\d+\s*-\s*(.+)$")]
    private static partial Regex SeerrTag();
}
