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

    private readonly IHttpClientFactory _http;
    private readonly Notifier _notifier;
    private readonly Store _store;
    private readonly Dictionary<string, SourceStatus> _status = [];
    private readonly Dictionary<string, (string Title, int? Year)> _titles = [];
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
            return page.TryGetProperty("pageInfo", out var info)
                ? $"Connected. {info.GetProperty("results").GetInt32()} requests found."
                : throw new InvalidOperationException("That address does not answer like Seerr.");
        }

        var list = await GetAsync(url, "api/v1/Request/movie", "ApiKey", apiKey, cancellationToken).ConfigureAwait(false);
        return list.ValueKind == JsonValueKind.Array
            ? $"Connected. {list.GetArrayLength()} movie requests found."
            : throw new InvalidOperationException("That address does not answer like Ombi.");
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
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException or UriFormatException)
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
            events.AddRange(Parsers.SeerrRequests(body, config.NotifyPartial));
            if (body.GetProperty("results").GetArrayLength() < PageSize)
            {
                break;
            }
        }

        var baseline = "seerr|" + config.SeerrUrl.Trim().TrimEnd('/');
        if (_store.Read(s => !s.Baselines.Contains(baseline)))
        {
            return events;
        }

        // The request list carries no titles; look them up only for requests not handled yet.
        var seen = _store.Read(s => s.Seen.Select(k => k[(k.IndexOf('|', StringComparison.Ordinal) + 1)..]).ToHashSet());
        var fresh = new List<RequestEvent>();
        foreach (var request in events.Where(e => !seen.Contains(e.Key + "|" + e.Kind)))
        {
            var (title, year) = await SeerrTitleAsync(config, request, cancellationToken).ConfigureAwait(false);
            fresh.Add(request with { Title = title, Year = year });
        }

        return fresh;
    }

    private async Task<(string Title, int? Year)> SeerrTitleAsync(PluginConfiguration config, RequestEvent request, CancellationToken cancellationToken)
    {
        if (request.Tmdb is null || !int.TryParse(request.Tmdb, out var tmdb))
        {
            return (string.Empty, null);
        }

        var path = request.MediaType == "series" ? $"api/v1/tv/{tmdb}" : $"api/v1/movie/{tmdb}";
        if (_titles.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var body = await GetAsync(config.SeerrUrl, path, "X-Api-Key", config.SeerrApiKey, cancellationToken).ConfigureAwait(false);
        var title = body.TryGetProperty("title", out var t) ? t.GetString() : body.TryGetProperty("name", out var n) ? n.GetString() : null;
        var date = body.TryGetProperty("releaseDate", out var r) ? r.GetString() : body.TryGetProperty("firstAirDate", out var f) ? f.GetString() : null;
        var result = (title ?? string.Empty, date?.Length >= 4 && int.TryParse(date[..4], out var year) ? year : (int?)null);
        _titles[path] = result;
        return result;
    }

    private async Task<IReadOnlyList<RequestEvent>> OmbiAsync(PluginConfiguration config, CancellationToken cancellationToken)
    {
        var movies = await GetAsync(config.OmbiUrl, "api/v1/Request/movie", "ApiKey", config.OmbiApiKey, cancellationToken).ConfigureAwait(false);
        var shows = await GetAsync(config.OmbiUrl, "api/v1/Request/tv", "ApiKey", config.OmbiApiKey, cancellationToken).ConfigureAwait(false);
        return [.. Parsers.OmbiMovies(movies), .. Parsers.OmbiShows(shows)];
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
