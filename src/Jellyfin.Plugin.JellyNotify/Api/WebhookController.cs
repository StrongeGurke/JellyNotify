using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.JellyNotify.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyNotify.Api;

/// <summary>Incoming webhooks. Protected by the webhook token, not by a Jellyfin login.</summary>
[ApiController]
[Route("JellyNotify/Webhook")]
[AllowAnonymous]
public class WebhookController : ControllerBase
{
    private readonly Notifier _notifier;
    private readonly Worker _worker;

    public WebhookController(Notifier notifier, Worker worker)
    {
        _notifier = notifier;
        _worker = worker;
    }

    [HttpPost("{source}")]
    [RequestSizeLimit(1024 * 1024)]
    public ActionResult<object> Receive([FromRoute] string source, [FromBody] JsonElement body, [FromQuery] string? token)
    {
        if (!Authorized(token))
        {
            return Unauthorized();
        }

        var config = Plugin.Instance!.Configuration;
        IReadOnlyList<RequestEvent> events;
        switch (source.ToLowerInvariant())
        {
            case "seerr" or "overseerr" or "jellyseerr":
                events = Parsers.SeerrWebhook(body, config.NotifyPartial);
                break;
            case "ombi":
                events = Parsers.OmbiWebhook(body, config.NotifyPartial);
                break;
            case "radarr" or "sonarr":
                events = Parsers.ArrWebhook(body);
                break;
            case "generic":
                events = Parsers.Generic(body);
                break;
            default:
                return NotFound();
        }

        // Unknown or irrelevant events answer 200 so the sender does not report errors.
        var results = events.Select(_notifier.Ingest).ToList();
        _worker.SyncSoon();
        return Ok(new { received = events.Count, results });
    }

    /// <summary>Seerr sends Authorization, Ombi Access-Token; Sonarr and Radarr can use the query.</summary>
    private bool Authorized(string? query)
    {
        var expected = Encoding.UTF8.GetBytes(Plugin.Instance!.Configuration.WebhookToken);
        var authorization = Request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            authorization = authorization[7..];
        }

        return expected.Length > 0 && new[] { query, authorization, Request.Headers["Access-Token"].ToString(), Request.Headers["X-JellyNotify-Token"].ToString() }
            .Any(value => !string.IsNullOrEmpty(value) && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value.Trim()), expected));
    }
}
