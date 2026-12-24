# Webhooks

Webhooks are optional for Seerr and Ombi (JellyNotify can poll them) and required for Sonarr, Radarr, bots and scripts.

Address: `https://your-jellyfin/JellyNotify/Webhook/<name>`. The token is shown on the settings page. Send it in a header if you can; a token in the address may end up in proxy logs.

| Accepted in | Used by |
| --- | --- |
| `Authorization: <token>` or `Authorization: Bearer <token>` | Seerr family |
| `Access-Token: <token>` | Ombi ("Application Token") |
| `X-JellyNotify-Token: <token>` | scripts |
| `?token=<token>` | Sonarr, Radarr |

## Seerr, Overseerr, Jellyseerr

Settings > Notifications > Webhook. URL `.../Webhook/seerr`, Authorization Header = token. Keep the default JSON payload and enable **Request Available** and **Request Declined**. The default payload identifies people by name; to use the linked account add `"requestedBy_jellyfinUserId": "{{requestedBy_jellyfinUserId}}"` inside `"{{request}}"`.

## Ombi

Settings > Notifications > Webhook. URL `.../Webhook/ombi`, Application Token = token.

## Radarr and Sonarr

Settings > Connect > Webhook, trigger **On File Import**, URL `.../Webhook/radarr?token=...` (or `sonarr`). The requester is taken from the tags of the movie or series, so enable **Tag Requests** for Radarr and Sonarr in Seerr. Upgrades are ignored.

## Anything else

`POST .../Webhook/generic`

```sh
curl -X POST https://your-jellyfin/JellyNotify/Webhook/generic \
  -H "X-JellyNotify-Token: $TOKEN" -H "Content-Type: application/json" \
  -d '{"user":"alice","title":"Dune","type":"movie","year":2021,"tmdbId":438631}'
```

| Field | Meaning |
| --- | --- |
| `title` | required |
| `user` or `userId` | required: Jellyfin user name or id |
| `type` | `movie`, `series`, `music`, `book` |
| `year`, `tmdbId`, `tvdbId`, `imdbId` | help to find the title |
| `status` | `available` (default) or `declined` |
| `message` | own text |
| `requestId` | the same id is announced only once |

The answer lists what happened per requester: `queued`, `waiting` (not in the library yet), `duplicate`, `unknown-user` or `disabled`.
