using System.Net.Mime;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.JellyNotify.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyNotify.Api;

public sealed record IdsRequest(IReadOnlyList<string>? Ids);

public sealed record PreferencesRequest(string? Theme, string? Layout, string? Accent, bool Popups);

public sealed record WishRequest(string? Title, string? MediaType, int? Year, string? Note);

/// <summary>What a signed-in user can see and change: only their own data.</summary>
[ApiController]
[Route("JellyNotify")]
[Authorize]
public partial class UserController : ControllerBase
{
    internal static readonly string[] Themes = ["jellyfin", "midnight", "amoled", "daylight", "neon", "sunset", "forest"];
    internal static readonly string[] Layouts = ["spotlight", "toast", "banner", "sheet"];
    private static readonly string[] MediaTypes = ["movie", "series", "music", "book"];

    private readonly Store _store;
    private readonly Notifier _notifier;
    private readonly MediaFinder _media;

    public UserController(Store store, Notifier notifier, MediaFinder media)
    {
        _store = store;
        _notifier = notifier;
        _media = media;
    }

    private Guid UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : Guid.Empty;

    [HttpGet("client.js")]
    [AllowAnonymous]
    public ActionResult Script() => Resource("client.js", "application/javascript");

    [HttpGet("client.css")]
    [AllowAnonymous]
    public ActionResult Style() => Resource("client.css", "text/css");

    [HttpGet("Me")]
    [Produces(MediaTypeNames.Application.Json)]
    public ActionResult<object> Me()
    {
        var userId = UserId;
        if (userId == Guid.Empty)
        {
            return BadRequest();
        }

        var config = Plugin.Instance!.Configuration;
        return _store.Read<object>(s =>
        {
            var own = s.Preferences.GetValueOrDefault(userId.ToString("N")) ?? new Preferences();
            var user = config.AllowUserAppearance ? own : new Preferences { Popups = own.Popups };
            return new
            {
                notifications = s.Notifications.Where(n => n.UserId == userId).OrderByDescending(n => n.Created).Take(50)
                    .Select(n => new { id = n.Id, kind = n.Kind, title = n.Title, text = n.Text, mediaType = n.MediaType, itemId = n.ItemId?.ToString("N"), created = n.Created, read = n.Read }).ToList(),
                wishes = !config.EnableWishlist ? null : s.Wishes.Where(w => w.UserId == userId).OrderByDescending(w => w.Created)
                    .Select(w => new { id = w.Id, title = w.Title, mediaType = w.MediaType, year = w.Year, note = w.Note, status = w.Status, created = w.Created }).ToList(),
                appearance = new
                {
                    theme = user.Theme ?? config.DefaultTheme,
                    layout = user.Layout ?? config.DefaultLayout,
                    accent = user.Accent,
                    popups = user.Popups,
                    customizable = config.AllowUserAppearance,
                    themes = Themes,
                    layouts = Layouts,
                },
            };
        });
    }

    [HttpPost("Me/Read")]
    public ActionResult MarkRead([FromBody] IdsRequest request)
    {
        var userId = UserId;
        var ids = request.Ids?.ToHashSet() ?? [];
        _store.Write(s => s.Notifications.Where(n => n.UserId == userId && ids.Contains(n.Id)).ToList().ForEach(n => n.Read = true));
        return NoContent();
    }

    [HttpDelete("Me/Notifications")]
    public ActionResult Clear()
    {
        var userId = UserId;
        _store.Write(s => s.Notifications.RemoveAll(n => n.UserId == userId));
        return NoContent();
    }

    [HttpPost("Me/Preferences")]
    public ActionResult SavePreferences([FromBody] PreferencesRequest request)
    {
        var userId = UserId;
        if (userId == Guid.Empty)
        {
            return BadRequest();
        }

        _store.Write(s => s.Preferences[userId.ToString("N")] = new Preferences
        {
            Theme = Themes.Contains(request.Theme) ? request.Theme : null,
            Layout = Layouts.Contains(request.Layout) ? request.Layout : null,
            Accent = request.Accent is not null && Color().IsMatch(request.Accent) ? request.Accent : null,
            Popups = request.Popups,
        });
        return NoContent();
    }

    [HttpPost("Me/Wishes")]
    [Produces(MediaTypeNames.Application.Json)]
    public ActionResult<object> AddWish([FromBody] WishRequest request)
    {
        var config = Plugin.Instance!.Configuration;
        var userId = UserId;
        if (!config.EnableWishlist || userId == Guid.Empty)
        {
            return NotFound();
        }

        var title = Text.Limit(request.Title, 150);
        var type = MediaTypes.Contains(request.MediaType) ? request.MediaType! : "movie";
        var year = request.Year is >= 1870 and <= 2200 ? request.Year : null;
        if (Text.Normalize(title).Length == 0)
        {
            return Ok(new { ok = false, message = "Please enter a title." });
        }

        if (_media.Find(null, type, title, year, null, null, null) is { } existing)
        {
            return Ok(new { ok = false, message = "Good news: this is already in the library.", itemId = existing.ToString("N") });
        }

        var message = _store.Write(s =>
        {
            var open = s.Wishes.Where(w => w.UserId == userId && w.Status == "open").ToList();
            if (open.Any(w => w.MediaType == type && Text.Normalize(w.Title) == Text.Normalize(title) && w.Year == year))
            {
                return "That is already on your wishlist.";
            }

            if (open.Count >= config.WishesPerUser)
            {
                return $"You have reached the limit of {config.WishesPerUser} open wishes.";
            }

            s.Wishes.Add(new Wish { UserId = userId, Title = title, MediaType = type, Year = year, Note = Text.Limit(request.Note, 300) });
            return null;
        });
        return Ok(new { ok = message is null, message = message ?? "Added to your wishlist." });
    }

    [HttpDelete("Me/Wishes/{id}")]
    public ActionResult DeleteWish([FromRoute] string id)
    {
        var userId = UserId;
        _store.Write(s => s.Wishes.RemoveAll(w => w.UserId == userId && w.Id == id));
        return NoContent();
    }

    private ActionResult Resource(string name, string contentType)
    {
        var stream = typeof(Plugin).Assembly.GetManifestResourceStream(typeof(Plugin).Namespace + ".Web." + name);
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return File(stream, contentType + "; charset=utf-8");
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Color();
}
