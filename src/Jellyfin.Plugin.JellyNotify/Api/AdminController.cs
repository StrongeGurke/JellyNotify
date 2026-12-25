using System.Net.Mime;
using System.Text.Json;
using Jellyfin.Plugin.JellyNotify.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyNotify.Api;

public sealed record SourceTestRequest(string? Source, string? Url, string? ApiKey);

public sealed record BroadcastRequest(string? Title, string? Message, string? UserId);

public sealed record WishStatusRequest(string? Status);

/// <summary>Endpoints of the settings page. Administrators only.</summary>
[ApiController]
[Route("JellyNotify/Admin")]
[Authorize(Policy = "RequiresElevation")]
[Produces(MediaTypeNames.Application.Json)]
public class AdminController : ControllerBase
{
    private readonly Store _store;
    private readonly Notifier _notifier;
    private readonly RequestSources _sources;
    private readonly UserDirectory _users;
    private readonly Worker _worker;

    public AdminController(Store store, Notifier notifier, RequestSources sources, UserDirectory users, Worker worker)
    {
        _store = store;
        _notifier = notifier;
        _sources = sources;
        _users = users;
        _worker = worker;
    }

    [HttpGet("Status")]
    public ActionResult<object> Status()
    {
        var users = _users.All();
        string Name(Guid id) => users.FirstOrDefault(u => u.Id == id)?.Name ?? "(deleted user)";
        return _store.Read<object>(s => new
        {
            version = typeof(Plugin).Assembly.GetName().Version?.ToString(3),
            sources = _sources.Status.ToDictionary(p => p.Key, p => new { at = p.Value.At, ok = p.Value.Ok, message = p.Value.Message }),
            unmatched = _notifier.Unmatched,
            waiting = s.Pending.Count,
            sent = s.Notifications.Count,
            unread = s.Notifications.Count(n => !n.Read),
            openWishes = s.Wishes.Count(w => w.Status == "open"),
            themes = UserController.Themes,
            layouts = UserController.Layouts,
            users = users.Select(u => new { id = u.Id.ToString("N"), name = u.Name }),
            wishes = s.Wishes.OrderBy(w => w.Status == "open" ? 0 : 1).ThenByDescending(w => w.Created).Take(100)
                .Select(w => new { id = w.Id, user = Name(w.UserId), title = w.Title, mediaType = w.MediaType, year = w.Year, note = w.Note, status = w.Status, created = w.Created }).ToList(),
        });
    }

    [HttpPost("Test")]
    public async Task<ActionResult<object>> Test([FromBody] SourceTestRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var message = await _sources.TestAsync(request.Source ?? "seerr", request.Url ?? string.Empty, request.ApiKey ?? string.Empty, cancellationToken).ConfigureAwait(false);
            return new { ok = true, message };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException or UriFormatException)
        {
            return new { ok = false, message = ex.Message };
        }
    }

    [HttpPost("Sync")]
    public ActionResult Sync()
    {
        _worker.SyncSoon();
        return NoContent();
    }

    [HttpPost("Broadcast")]
    public ActionResult<object> Broadcast([FromBody] BroadcastRequest request)
    {
        var title = Text.Limit(request.Title, 120);
        var message = Text.Limit(request.Message, 1000);
        if (title.Length == 0 || message.Length == 0)
        {
            return new { ok = false, message = "Title and message are required." };
        }

        var users = _users.All().Select(u => u.Id).ToList();
        if (!string.IsNullOrEmpty(request.UserId))
        {
            users = users.Where(id => id.ToString("N") == request.UserId).ToList();
        }

        _notifier.Broadcast(users, title, message);
        return new { ok = true, message = $"Sent to {users.Count} user(s)." };
    }

    [HttpPost("Token")]
    public ActionResult NewToken()
    {
        Plugin.Instance!.Configuration.WebhookToken = Plugin.NewToken();
        Plugin.Instance.SaveConfiguration();
        return NoContent();
    }

    [HttpPost("Wishes/{id}")]
    public ActionResult SetWish([FromRoute] string id, [FromBody] WishStatusRequest request)
    {
        if (request.Status is "fulfilled" or "declined")
        {
            return _notifier.CloseWish(id, request.Status) ? NoContent() : NotFound();
        }

        if (request.Status == "delete")
        {
            _store.Write(s => s.Wishes.RemoveAll(w => w.Id == id));
            return NoContent();
        }

        return BadRequest();
    }
}
