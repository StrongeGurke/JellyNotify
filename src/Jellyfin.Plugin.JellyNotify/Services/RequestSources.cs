using System.Text.Json;
using Jellyfin.Plugin.JellyNotify.Configuration;
using MediaBrowser.Common.Net;

namespace Jellyfin.Plugin.JellyNotify.Services;

public sealed record SourceStatus(DateTime At, bool Ok, string Message);

/// <summary>Polls the request systems, so no webhook has to be configured.</summary>
public sealed class RequestSources
{
    private const int PageSize = 100;
    private const int MaxPages = 20;
    private const int MaxTitleFailures = 3;

    private readonly IHttpClientFactory _http;
    private readonly Notifier _notifier;
    private readonly Store _store;
    private readonly Dictionary<string, SourceStatus> _status = [];
    private readonly Dictionary<string, (string Title, int? Year)> _titles = [];
    private readonly Dictionary<string, int> _titleFailures = [];
    private readonly SemaphoreSlim _running = new(1, 1);

    public RequestSources(IHttpClientFactory http, Notifier notifier, Store store)
    {
        _http = http;
        _notifier = notifier;
        _store = store;
    }

    public IReadOnlyDictionary<string, SourceStatus> Status
    {
        get
        {
            lock (_status)
            {
                return new Dictionary<string, SourceStatus>(_status);
            }
        }
    }

    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        await _running.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var config = Plugin.Instance!.Configuration;
            if (!string.IsNullOrWhiteSpace(config.SeerrUrl))
            {
                await RunAsync("seerr", config.SeerrUrl, () => SeerrAsync(config, cancellationToken)).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(config.OmbiUrl))
            {
                await RunAsync("ombi", config.OmbiUrl, () => OmbiAsync(config, cancellationToken)).ConfigureAwait(false);
            }
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>Checks address and key without changing anything.</summary>
    public async Task<string> TestAsync(string source, string url, string apiKey, CancellationToken cancellationToken)
    {
        if (source == "seerr")
        {
            var page = await GetAsync(url, "api/v1/request?take=1&skip=0", "X-Api-Key", apiKey, cancellationToken).ConfigureAwait(false);
            return page.ValueKind == JsonValueKind.Object && page.TryGetProperty("pageInfo", out var info)
                && info.ValueKind == JsonValueKind.Object && info.TryGetProperty("results", out var count) && count.TryGetInt32(out var number)
                ? $"Connected. {number} requests found."
                : throw new InvalidOperationException("That address does not answer like Seerr.");
        }

        var list = await GetAsync(url, "api/v1/Request/movie", "ApiKey", apiKey, cancellationToken).ConfigureAwait(false);
        return $"Connected. {List(list, "Ombi").GetArrayLength()} movie requests found.";
    }

    private async Task RunAsync(string source, string url, Func<Task<IReadOnlyList<RequestEvent>>> fetch)
    {
        try
        {
            var events = await fetch().ConfigureAwait(false);
            var baseline = source + "|" + url.Trim().TrimEnd('/');
            string message;
            if (_store.Read(s => !s.Baselines.Contains(baseline)))
            {
                // First contact: what is already available is old news.
                _notifier.Skip(events, baseline);
                message = $"Connected. {events.Count} earlier requests recorded without notifying.";
            }
            else
            {
                var sent = 0;
                foreach (var request in events)
                {
                    if (_notifier.Ingest(request) is "queued" or "waiting")
                    {
                        sent++;
                    }
                }

                message = $"Checked {events.Count} finished requests, {sent} new.";
            }

            SetStatus(source, true, message);
        }
        catch (Exception ex) when (IsBadAnswer(ex))
        {
            SetStatus(source, false, ex.Message);
        }
    }

    private void SetStatus(string source, bool ok, string message)
    {
        lock (_status)
        {
            _status[source] = new SourceStatus(DateTime.UtcNow, ok, message);
        }
    }

    private async Task<IReadOnlyList<RequestEvent>> SeerrAsync(PluginConfiguration config, CancellationToken cancellationToken)
    {
        var events = new List<RequestEvent>();
        for (var page = 0; page < MaxPages; page++)
        {
            var body = await GetAsync(config.SeerrUrl, $"api/v1/request?take={PageSize}&skip={page * PageSize}&filter=all&sort=modified", "X-Api-Key", config.SeerrApiKey, cancellationToken).ConfigureAwait(false);
            var results = List(body.ValueKind == JsonValueKind.Object && body.TryGetProperty("results", out var value) ? value : default, "Seerr");
            events.AddRange(Parsers.SeerrRequests(body, config.NotifyPartial));
            if (results.GetArrayLength() < PageSize)
            {
                break;
            }
        }

        var baseline = "seerr|" + config.SeerrUrl.Trim().TrimEnd('/');
        var first = _store.Read(s => !s.Baselines.Contains(baseline));
        var seen = _store.Read(s => s.Seen.Select(k => k[(k.IndexOf('|', StringComparison.Ordinal) + 1)..]).ToHashSet());
        var fresh = new List<RequestEvent>();
        foreach (var request in events.Where(e => first || !seen.Contains(e.Key + "|" + e.Kind)))
        {
            // On first contact, a request that cannot be checked is taken for an old one.
            if (request.SeasonsToCheck is { } seasons
                && !(await SeerrDetailsAsync(config, request, cancellationToken).ConfigureAwait(false) is { } show
                    ? Parsers.SeerrHasSeason(show, seasons, request.Is4K)
                    : first))
            {
                continue;
            }

            if (first)
            {
                fresh.Add(request);
            }
            else if (await SeerrTitleAsync(config, request, cancellationToken).ConfigureAwait(false) is { } found)
            {
                fresh.Add(request with { Title = found.Title, Year = found.Year });
            }
        }

        return fresh;
    }

    /// <summary>The request list carries no titles. Null means: not now, try again at the next check.</summary>
    private async Task<(string Title, int? Year)?> SeerrTitleAsync(PluginConfiguration config, RequestEvent request, CancellationToken cancellationToken)
    {
        var path = DetailsPath(request);
        if (path is null)
        {
            return (string.Empty, null);
        }

        if (_titles.TryGetValue(path, out var cached))
        {
            return cached;
        }

        if (await SeerrDetailsAsync(config, request, cancellationToken).ConfigureAwait(false) is not null)
        {
            return _titles[path];
        }

        // Some titles are gone from the film database for good. Their requesters are told without the name.
        var failures = _titleFailures[path] = _titleFailures.GetValueOrDefault(path) + 1;
        return failures < MaxTitleFailures ? null : (string.Empty, null);
    }

    /// <summary>Details of the requested title, or null if Seerr has none at the moment. Remembers the name.</summary>
    private async Task<JsonElement?> SeerrDetailsAsync(PluginConfiguration config, RequestEvent request, CancellationToken cancellationToken)
    {
        if (DetailsPath(request) is not { } path)
        {
            return null;
        }

        try
        {
            var body = await GetAsync(config.SeerrUrl, path, "X-Api-Key", config.SeerrApiKey, cancellationToken).ConfigureAwait(false);
            var title = body.TryGetProperty("title", out var t) ? t.GetString() : body.TryGetProperty("name", out var n) ? n.GetString() : null;
            var date = body.TryGetProperty("releaseDate", out var r) ? r.GetString() : body.TryGetProperty("firstAirDate", out var f) ? f.GetString() : null;
            _titles[path] = (title ?? string.Empty, date?.Length >= 4 && int.TryParse(date[..4], out var year) ? year : null);
            _titleFailures.Remove(path);
            return body;
        }
        catch (Exception ex) when (IsBadAnswer(ex) && !cancellationToken.IsCancellationRequested)
        {
            // One title must not hold up all others.
            return null;
        }
    }

    private static string? DetailsPath(RequestEvent request)
        => int.TryParse(request.Tmdb, out var tmdb) ? (request.MediaType == "series" ? $"api/v1/tv/{tmdb}" : $"api/v1/movie/{tmdb}") : null;

    private static bool IsBadAnswer(Exception ex)
        => ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException or UriFormatException;

    private static JsonElement List(JsonElement list, string app)
        => list.ValueKind == JsonValueKind.Array ? list : throw new InvalidOperationException($"That address does not answer like {app}.");

    private async Task<IReadOnlyList<RequestEvent>> OmbiAsync(PluginConfiguration config, CancellationToken cancellationToken)
    {
        var movies = await GetAsync(config.OmbiUrl, "api/v1/Request/movie", "ApiKey", config.OmbiApiKey, cancellationToken).ConfigureAwait(false);
        var shows = await GetAsync(config.OmbiUrl, "api/v1/Request/tv", "ApiKey", config.OmbiApiKey, cancellationToken).ConfigureAwait(false);
        return [.. Parsers.OmbiMovies(List(movies, "Ombi")), .. Parsers.OmbiShows(List(shows, "Ombi"))];
    }

    private async Task<JsonElement> GetAsync(string url, string path, string header, string apiKey, CancellationToken cancellationToken)
    {
        var address = new Uri(url.Trim().TrimEnd('/') + "/" + path, UriKind.Absolute);
        if (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("The address must start with http:// or https://.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation(header, apiKey.Trim());
        using var client = _http.CreateClient(NamedClient.Default);
        client.Timeout = TimeSpan.FromSeconds(30);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The server answered {(int)response.StatusCode}. Check the address and the API key.");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        return document.RootElement.Clone();
    }
}
